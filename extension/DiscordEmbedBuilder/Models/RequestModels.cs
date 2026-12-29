using DiscordEmbedBuilder.Models;

namespace DiscordEmbedBuilder.Models;

public sealed record ResolvedWebhook(
    string BucketKey,
    string MaskedLabel,
    string BaseUrl,
    string? DefaultThreadId,
    bool DefaultWait)
{
    public string BuildSendUrl(string? threadId, bool wait)
    {
        return AppendQuery(BaseUrl, threadId ?? DefaultThreadId, wait || DefaultWait);
    }

    public string BuildMessageUrl(string messageId, string? threadId)
    {
        string baseMsgUrl = $"{BaseUrl}/messages/{messageId}";
        return AppendQuery(baseMsgUrl, threadId ?? DefaultThreadId, wait: false);
    }

    private static string AppendQuery(string url, string? threadId, bool wait)
    {
        bool hasThread = !string.IsNullOrWhiteSpace(threadId);
        if (!hasThread && !wait) return url;

        var parts = new List<string>(2);
        if (wait) parts.Add("wait=true");
        if (hasThread) parts.Add($"thread_id={Uri.EscapeDataString(threadId!.Trim())}");
        return $"{url}?{string.Join("&", parts)}";
    }
}

public sealed record BuiltWebhookRequest(
    DiscordWebhookPayload Payload,
    string? ThreadId,
    bool WaitForResponse);
