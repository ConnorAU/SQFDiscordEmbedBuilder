using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace DiscordEmbedBuilder.Core;

public delegate int ArmaExtensionCallback(string name, string function, string data);

internal sealed class ChunkTransfer
{
    public required string Webhook { get; init; }
    public required string Action { get; init; }
    public string? MessageId { get; init; }
    public string? ThreadId { get; init; }
    public StringBuilder Buffer { get; } = new(4096);
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
}

public sealed class ExtensionRuntime
{
    public static ExtensionRuntime Instance { get; } = new();

    private const int MaxChunkTransfers = 64;
    private const int MaxChunkBytes = 256 * 1024;
    private static readonly TimeSpan ChunkExpiry = TimeSpan.FromMinutes(2);

    private readonly object _initLock = new();
    private readonly ConcurrentDictionary<string, ChunkTransfer> _chunks = new(StringComparer.Ordinal);
    private string _sessionKey;
    private bool _initialized;
    private ArmaExtensionCallback? _callback;

    public ExtensionRuntime()
    {
        _sessionKey = GenerateSessionKey();
    }

    public string SessionKey => _sessionKey;
    public bool IsInitialized => _initialized;

    public void RegisterCallback(ArmaExtensionCallback? callback)
    {
        _callback = callback;
    }

    internal void EmitCallback(string function, string data)
    {
        ArmaExtensionCallback? cb = _callback;
        if (cb == null) return;

        try
        {
            cb("DiscordEmbedBuilder", function, data);
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error($"Callback '{function}' threw an exception.", ex);
        }
    }

    public string HandleCommand(string function)
    {
        string cmd = (function ?? string.Empty).Trim();
        switch (cmd.ToLowerInvariant())
        {
            case "init":
                lock (_initLock)
                {
                    if (_initialized)
                    {
                        ExtensionLogger.Warn("Blocked duplicate initialization attempt.");
                        return string.Empty;
                    }
                    _initialized = true;
                    ExtensionLogger.Info($"DiscordEmbedBuilder v{NativeEntry.ExtensionVersion} initialized.");
                    return _sessionKey;
                }

            case "version":
                return NativeEntry.ExtensionVersion;

            case "status":
                return BuildStatusJson();

            default:
                return string.Empty;
        }
    }

    public string HandleCommandArgs(string function, string[] rawArgs, out int code)
    {
        string fn = (function ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(fn))
        {
            code = 400;
            return "MISSING FUNCTION";
        }

        if (SecureEquals(fn, _sessionKey))
        {
            return HandleLegacySend(rawArgs, out code);
        }

        if (rawArgs.Length < 1)
        {
            code = 401;
            return "MISSING SESSION KEY";
        }

        string providedKey = UnquoteSqfArg(rawArgs[0]);
        if (!SecureEquals(providedKey, _sessionKey))
        {
            ExtensionLogger.Warn($"Rejected unauthorized command '{fn}'.");
            code = 401;
            return "INCORRECT SESSION KEY";
        }

        switch (fn.ToLowerInvariant())
        {
            case "ping":
                code = 0;
                return "pong";

            case "version":
                code = 0;
                return NativeEntry.ExtensionVersion;

            case "status":
                code = 0;
                return BuildStatusJson();

            case "chunk_begin":
                return HandleChunkBegin(rawArgs, out code);

            case "chunk_part":
                return HandleChunkPart(rawArgs, out code);

            case "chunk_commit":
                return HandleChunkCommit(rawArgs, out code);

            default:
                code = 400;
                return $"UNKNOWN COMMAND: {fn}";
        }
    }

    private string HandleLegacySend(string[] rawArgs, out int code)
    {
        if (rawArgs.Length != 6)
        {
            code = 400;
            return "INCORRECT NUMBER OF ARGUMENTS";
        }

        code = 1;
        return "ACCEPTED";
    }

    private string HandleChunkBegin(string[] rawArgs, out int code)
    {
        PurgeExpiredChunks();
        if (rawArgs.Length < 3)
        {
            code = 400;
            return "EXPECTED [key, transferId, webhook, (action), (messageId), (threadId)]";
        }

        if (_chunks.Count >= MaxChunkTransfers)
        {
            code = 429;
            return "TOO MANY ACTIVE CHUNK TRANSFERS";
        }

        string transferId = UnquoteSqfArg(rawArgs[1]);
        string webhook = UnquoteSqfArg(rawArgs[2]);
        string action = rawArgs.Length >= 4 ? UnquoteSqfArg(rawArgs[3]) : "send";
        string? messageId = rawArgs.Length >= 5 ? UnquoteSqfArg(rawArgs[4]) : null;
        string? threadId = rawArgs.Length >= 6 ? UnquoteSqfArg(rawArgs[5]) : null;

        if (string.IsNullOrWhiteSpace(transferId) || string.IsNullOrWhiteSpace(webhook))
        {
            code = 400;
            return "INVALID TRANSFER PARAMETERS";
        }

        _chunks[transferId] = new ChunkTransfer
        {
            Webhook = webhook,
            Action = string.IsNullOrWhiteSpace(action) ? "send" : action.Trim().ToLowerInvariant(),
            MessageId = string.IsNullOrWhiteSpace(messageId) ? null : messageId.Trim(),
            ThreadId = string.IsNullOrWhiteSpace(threadId) ? null : threadId.Trim()
        };

        code = 0;
        return "OK";
    }

    private string HandleChunkPart(string[] rawArgs, out int code)
    {
        if (rawArgs.Length < 3)
        {
            code = 400;
            return "EXPECTED [key, transferId, chunk]";
        }

        string transferId = UnquoteSqfArg(rawArgs[1]);
        string chunk = UnquoteSqfArg(rawArgs[2]);

        if (!_chunks.TryGetValue(transferId, out ChunkTransfer? transfer))
        {
            code = 404;
            return "UNKNOWN TRANSFER ID";
        }

        if (transfer.Buffer.Length + chunk.Length > MaxChunkBytes)
        {
            _chunks.TryRemove(transferId, out _);
            code = 413;
            return "PAYLOAD TOO LARGE";
        }

        transfer.Buffer.Append(chunk);
        code = 0;
        return "OK";
    }

    private string HandleChunkCommit(string[] rawArgs, out int code)
    {
        if (rawArgs.Length < 2)
        {
            code = 400;
            return "EXPECTED [key, transferId, (requestId)]";
        }

        string transferId = UnquoteSqfArg(rawArgs[1]);
        if (!_chunks.TryRemove(transferId, out ChunkTransfer? transfer))
        {
            code = 404;
            return "UNKNOWN TRANSFER ID";
        }

        code = 0;
        return $"COMMITTED:{transfer.Buffer.Length}";
    }

    private void PurgeExpiredChunks()
    {
        DateTime cutoff = DateTime.UtcNow - ChunkExpiry;
        foreach (var kv in _chunks)
        {
            if (kv.Value.CreatedUtc < cutoff)
            {
                _chunks.TryRemove(kv.Key, out _);
            }
        }
    }

    private string BuildStatusJson()
    {
        return $"{{\"version\":\"{NativeEntry.ExtensionVersion}\",\"initialized\":{(_initialized ? "true" : "false")},\"activeChunks\":{_chunks.Count}}}";
    }

    internal static string UnquoteSqfArg(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
        {
            return raw.Substring(1, raw.Length - 2).Replace("\"\"", "\"");
        }
        return raw;
    }

    internal static bool SecureEquals(string? a, string? b)
    {
        if (a == null || b == null) return false;
        byte[] ba = Encoding.UTF8.GetBytes(a);
        byte[] bb = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    internal static string GenerateSessionKey()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
