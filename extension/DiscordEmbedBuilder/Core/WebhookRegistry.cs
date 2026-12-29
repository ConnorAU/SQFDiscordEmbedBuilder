using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using DiscordEmbedBuilder.Models;

namespace DiscordEmbedBuilder.Core;

public sealed class WebhookRegistry
{
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com",
        "discordapp.com",
        "canary.discord.com",
        "ptb.discord.com"
    };

    private static readonly Regex WebhookPathRegex = new(
        @"^/(?:api(?:/v\d+)?/)?webhooks/(?<id>\d{15,22})/(?<token>[A-Za-z0-9._\-]{20,256})/?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex RawPairRegex = new(
        @"^(?<id>\d{15,22})/(?<token>[A-Za-z0-9._\-]{20,256})$",
        RegexOptions.Compiled);

    private readonly ConcurrentDictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _aliases.Count;

    public int LoadFromDisk(string? explicitFilePath = null)
    {
        string? filePath = ResolveConfigFilePath(explicitFilePath);
        _aliases.Clear();

        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            return 0;
        }

        try
        {
            string json = File.ReadAllText(filePath);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                ExtensionLogger.Warn($"Ignoring invalid webhooks config at '{filePath}': root must be a JSON object.");
                return 0;
            }

            JsonElement mapRoot = doc.RootElement;
            if (doc.RootElement.TryGetProperty("logEnabled", out var logElem) && logElem.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                ExtensionLogger.Enabled = logElem.GetBoolean();
            }

            if (doc.RootElement.TryGetProperty("webhooks", out var nested) && nested.ValueKind == JsonValueKind.Object)
            {
                mapRoot = nested;
            }

            foreach (var prop in mapRoot.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    string? target = prop.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(prop.Name) && !string.IsNullOrWhiteSpace(target))
                    {
                        _aliases[prop.Name.Trim()] = target.Trim();
                    }
                }
            }

            ExtensionLogger.Info($"Loaded {_aliases.Count} webhook alias(es) from '{filePath}'.");
            return _aliases.Count;
        }
        catch (Exception ex)
        {
            ExtensionLogger.Error($"Failed reading webhooks config '{filePath}'.", ex);
            return 0;
        }
    }

    public void RegisterAlias(string alias, string target)
    {
        if (!string.IsNullOrWhiteSpace(alias) && !string.IsNullOrWhiteSpace(target))
        {
            _aliases[alias.Trim()] = target.Trim();
        }
    }

    public bool TryResolve(string input, out ResolvedWebhook? resolved, out string error)
    {
        resolved = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Webhook target is empty.";
            return false;
        }

        string candidate = input.Trim();
        if (_aliases.TryGetValue(candidate, out string? mapped))
        {
            candidate = mapped;
        }

        string? query = null;
        int qIdx = candidate.IndexOf('?');
        if (qIdx >= 0)
        {
            query = candidate.Substring(qIdx + 1);
            candidate = candidate.Substring(0, qIdx);
        }

        string host = "discord.com";
        string id;
        string token;

        if (candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
            {
                error = "Malformed webhook URL.";
                return false;
            }
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                error = "Discord webhooks require HTTPS.";
                return false;
            }
            if (!AllowedHosts.Contains(uri.Host))
            {
                error = $"Disallowed webhook host '{uri.Host}'. Only official Discord webhook hosts are permitted.";
                return false;
            }

            Match m = WebhookPathRegex.Match(uri.AbsolutePath);
            if (!m.Success)
            {
                error = "Invalid Discord webhook URL path.";
                return false;
            }

            host = uri.Host.ToLowerInvariant();
            id = m.Groups["id"].Value;
            token = m.Groups["token"].Value;
        }
        else
        {
            candidate = candidate.TrimStart('/');
            if (candidate.StartsWith("api/webhooks/", StringComparison.OrdinalIgnoreCase))
            {
                candidate = candidate.Substring("api/webhooks/".Length);
            }
            else if (candidate.StartsWith("webhooks/", StringComparison.OrdinalIgnoreCase))
            {
                candidate = candidate.Substring("webhooks/".Length);
            }

            Match m = RawPairRegex.Match(candidate);
            if (!m.Success)
            {
                error = $"Webhook '{MaskForError(input)}' is neither a registered alias nor a valid Discord webhook id/token.";
                return false;
            }

            id = m.Groups["id"].Value;
            token = m.Groups["token"].Value;
        }

        string? defaultThreadId = null;
        bool defaultWait = false;
        if (!string.IsNullOrWhiteSpace(query))
        {
            foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string k = Uri.UnescapeDataString(pair.Substring(0, eq)).Trim();
                string v = Uri.UnescapeDataString(pair.Substring(eq + 1)).Trim();
                if (k.Equals("thread_id", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(v))
                {
                    defaultThreadId = v;
                }
                else if (k.Equals("wait", StringComparison.OrdinalIgnoreCase))
                {
                    defaultWait = v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1";
                }
            }
        }

        resolved = new ResolvedWebhook(
            BucketKey: $"{host}/{id}",
            MaskedLabel: $"{id}/***",
            BaseUrl: $"https://{host}/api/webhooks/{id}/{token}",
            DefaultThreadId: defaultThreadId,
            DefaultWait: defaultWait);
        return true;
    }

    private static string? ResolveConfigFilePath(string? explicitFilePath)
    {
        if (!string.IsNullOrWhiteSpace(explicitFilePath))
        {
            return explicitFilePath;
        }

        string[] candidates =
        {
            Path.Combine(ExtensionPaths.BaseDirectory, "webhooks.json"),
            Path.Combine(ExtensionPaths.DataDirectory, "webhooks.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "webhooks.json")
        };

        foreach (string path in candidates)
        {
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static string MaskForError(string raw)
    {
        int slash = raw.IndexOf('/');
        return slash > 0 ? raw.Substring(0, slash) + "/***" : raw;
    }
}
