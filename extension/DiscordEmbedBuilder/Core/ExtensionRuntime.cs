using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DiscordEmbedBuilder.Http;
using DiscordEmbedBuilder.Models;
using DiscordEmbedBuilder.Parsing;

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

public sealed class ExtensionRuntime : IDisposable
{
    public static ExtensionRuntime Instance { get; } = new();

    private const int MaxChunkTransfers = 64;
    private const int MaxChunkBytes = 256 * 1024;
    private static readonly TimeSpan ChunkExpiry = TimeSpan.FromMinutes(2);
    private static readonly Regex SnowflakeRegex = new(@"^\d{15,22}$", RegexOptions.Compiled);

    private readonly object _initLock = new();
    private readonly ConcurrentDictionary<string, ChunkTransfer> _chunks = new(StringComparer.Ordinal);
    private readonly WebhookRegistry _registry;
    private readonly DiscordWebhookClient _client;
    private string _sessionKey;
    private bool _initialized;
    private ArmaExtensionCallback? _callback;

    public ExtensionRuntime(HttpMessageHandler? customHttpHandler = null, WebhookRegistry? registry = null)
    {
        _sessionKey = GenerateSessionKey();
        _registry = registry ?? new WebhookRegistry();
        _client = new DiscordWebhookClient(customHttpHandler, OnWebhookDeliveryComplete);
    }

    public string SessionKey => _sessionKey;
    public bool IsInitialized => _initialized;
    public WebhookRegistry Webhooks => _registry;
    public DiscordWebhookClient Client => _client;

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

    private void OnWebhookDeliveryComplete(ExtensionCallbackDto result)
    {
        if (_callback == null) return;
        string json = JsonSerializer.Serialize(result, DiscordJsonContext.Default.ExtensionCallbackDto);
        EmitCallback(result.Action, json);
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
                    int aliases = _registry.LoadFromDisk();
                    ExtensionLogger.Info($"DiscordEmbedBuilder v{NativeEntry.ExtensionVersion} initialized ({aliases} webhook alias(es) loaded).");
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

            case "reload":
                int count = _registry.LoadFromDisk(rawArgs.Length >= 2 ? UnquoteSqfArg(rawArgs[1]) : null);
                code = 0;
                return count.ToString();

            case "send":
                return HandleJsonSend(rawArgs, out code);

            case "edit":
                return HandleJsonEdit(rawArgs, out code);

            case "delete":
                return HandleDeleteMessage(rawArgs, out code);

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

        string rawWebhook = UnquoteSqfArg(rawArgs[0]);
        if (!_registry.TryResolve(rawWebhook, out ResolvedWebhook? webhook, out string err) || webhook == null)
        {
            ExtensionLogger.Warn($"Rejected legacy send: {err}");
            code = 400;
            return err;
        }

        try
        {
            BuiltWebhookRequest built = PayloadBuilder.BuildFromLegacyArgs(rawArgs);
            string jsonBody = PayloadBuilder.SerializePayload(built.Payload);
            string url = webhook.BuildSendUrl(built.ThreadId, built.WaitForResponse);

            _client.Enqueue(new WebhookJob(WebhookAction.Send, webhook, url, jsonBody, RequestId: null));
            code = 1;
            return "OK";
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error("Failed building legacy Discord webhook payload.", ex);
            code = 400;
            return ex.Message;
        }
    }

    private string HandleJsonSend(string[] rawArgs, out int code)
    {
        if (rawArgs.Length < 3)
        {
            code = 400;
            return "EXPECTED [key, webhook, jsonPayload, (requestId)]";
        }

        string rawWebhook = UnquoteSqfArg(rawArgs[1]);
        string jsonPayload = UnquoteSqfArg(rawArgs[2]);
        string? requestId = rawArgs.Length >= 4 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[3])) : null;

        return DispatchSendPayload(rawWebhook, jsonPayload, overrideThreadId: null, requestId, out code);
    }

    private string HandleJsonEdit(string[] rawArgs, out int code)
    {
        if (rawArgs.Length < 4)
        {
            code = 400;
            return "EXPECTED [key, webhook, messageId, jsonPayload, (threadId), (requestId)]";
        }

        string rawWebhook = UnquoteSqfArg(rawArgs[1]);
        string messageId = UnquoteSqfArg(rawArgs[2]).Trim();
        string jsonPayload = UnquoteSqfArg(rawArgs[3]);
        string? threadId = rawArgs.Length >= 5 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[4])) : null;
        string? requestId = rawArgs.Length >= 6 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[5])) : null;

        return DispatchEditPayload(rawWebhook, messageId, jsonPayload, threadId, requestId, out code);
    }

    private string HandleDeleteMessage(string[] rawArgs, out int code)
    {
        if (rawArgs.Length < 3)
        {
            code = 400;
            return "EXPECTED [key, webhook, messageId, (threadId), (requestId)]";
        }

        string rawWebhook = UnquoteSqfArg(rawArgs[1]);
        string messageId = UnquoteSqfArg(rawArgs[2]).Trim();
        string? threadId = rawArgs.Length >= 4 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[3])) : null;
        string? requestId = rawArgs.Length >= 5 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[4])) : null;

        if (!SnowflakeRegex.IsMatch(messageId))
        {
            code = 400;
            return "INVALID MESSAGE ID";
        }

        if (!_registry.TryResolve(rawWebhook, out ResolvedWebhook? webhook, out string err) || webhook == null)
        {
            code = 400;
            return err;
        }

        string url = webhook.BuildMessageUrl(messageId, threadId);
        _client.Enqueue(new WebhookJob(WebhookAction.Delete, webhook, url, JsonBody: null, requestId));
        code = 0;
        return "QUEUED";
    }

    private string DispatchSendPayload(string rawWebhook, string jsonPayload, string? overrideThreadId, string? requestId, out int code)
    {
        if (!_registry.TryResolve(rawWebhook, out ResolvedWebhook? webhook, out string err) || webhook == null)
        {
            code = 400;
            return err;
        }

        try
        {
            BuiltWebhookRequest built = PayloadBuilder.BuildFromJson(jsonPayload);
            string jsonBody = PayloadBuilder.SerializePayload(built.Payload);
            bool wait = built.WaitForResponse || !string.IsNullOrEmpty(requestId);
            string url = webhook.BuildSendUrl(overrideThreadId ?? built.ThreadId, wait);

            _client.Enqueue(new WebhookJob(WebhookAction.Send, webhook, url, jsonBody, requestId));
            code = 0;
            return "QUEUED";
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error("Failed building JSON Discord webhook payload.", ex);
            code = 400;
            return ex.Message;
        }
    }

    private string DispatchEditPayload(string rawWebhook, string messageId, string jsonPayload, string? overrideThreadId, string? requestId, out int code)
    {
        if (!SnowflakeRegex.IsMatch(messageId))
        {
            code = 400;
            return "INVALID MESSAGE ID";
        }

        if (!_registry.TryResolve(rawWebhook, out ResolvedWebhook? webhook, out string err) || webhook == null)
        {
            code = 400;
            return err;
        }

        try
        {
            BuiltWebhookRequest built = PayloadBuilder.BuildFromJson(jsonPayload);
            string jsonBody = PayloadBuilder.SerializePayload(built.Payload);
            string url = webhook.BuildMessageUrl(messageId, overrideThreadId ?? built.ThreadId);

            _client.Enqueue(new WebhookJob(WebhookAction.Edit, webhook, url, jsonBody, requestId));
            code = 0;
            return "QUEUED";
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error("Failed building JSON Discord webhook edit payload.", ex);
            code = 400;
            return ex.Message;
        }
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
        string? messageId = rawArgs.Length >= 5 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[4])) : null;
        string? threadId = rawArgs.Length >= 6 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[5])) : null;

        if (string.IsNullOrWhiteSpace(transferId) || string.IsNullOrWhiteSpace(webhook))
        {
            code = 400;
            return "INVALID TRANSFER PARAMETERS";
        }

        _chunks[transferId] = new ChunkTransfer
        {
            Webhook = webhook,
            Action = string.IsNullOrWhiteSpace(action) ? "send" : action.Trim().ToLowerInvariant(),
            MessageId = messageId,
            ThreadId = threadId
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
        string? requestId = rawArgs.Length >= 3 ? NullIfWhiteSpace(UnquoteSqfArg(rawArgs[2])) : null;

        if (!_chunks.TryRemove(transferId, out ChunkTransfer? transfer))
        {
            code = 404;
            return "UNKNOWN TRANSFER ID";
        }

        string fullJson = transfer.Buffer.ToString();
        if (transfer.Action == "edit")
        {
            if (string.IsNullOrWhiteSpace(transfer.MessageId))
            {
                code = 400;
                return "MISSING MESSAGE ID FOR EDIT TRANSFER";
            }
            return DispatchEditPayload(transfer.Webhook, transfer.MessageId, fullJson, transfer.ThreadId, requestId, out code);
        }

        return DispatchSendPayload(transfer.Webhook, fullJson, transfer.ThreadId, requestId, out code);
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
        var dto = new ExtensionStatusDto
        {
            Version = NativeEntry.ExtensionVersion,
            Initialized = _initialized,
            ActiveChunks = _chunks.Count,
            WebhooksLoaded = _registry.Count,
            Queued = _client.QueuedCount,
            Sent = _client.SentCount,
            Failed = _client.FailedCount,
            RateLimited = _client.RateLimitedCount
        };
        return JsonSerializer.Serialize(dto, DiscordJsonContext.Default.ExtensionStatusDto);
    }

    public void Dispose()
    {
        _client.Dispose();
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

    private static string? NullIfWhiteSpace(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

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
