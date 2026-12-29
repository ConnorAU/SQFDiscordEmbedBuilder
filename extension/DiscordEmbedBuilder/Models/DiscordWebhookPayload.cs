using System.Text.Json.Serialization;

namespace DiscordEmbedBuilder.Models;

public sealed class DiscordWebhookPayload
{
    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("username")]
    public string? Username { get; set; }

    [JsonPropertyName("avatar_url")]
    public string? AvatarUrl { get; set; }

    [JsonPropertyName("tts")]
    public bool? Tts { get; set; }

    [JsonPropertyName("embeds")]
    public List<DiscordEmbed>? Embeds { get; set; }

    [JsonPropertyName("allowed_mentions")]
    public DiscordAllowedMentions? AllowedMentions { get; set; }

    [JsonPropertyName("flags")]
    public int? Flags { get; set; }

    [JsonPropertyName("thread_name")]
    public string? ThreadName { get; set; }

    [JsonPropertyName("applied_tags")]
    public List<string>? AppliedTags { get; set; }
}

public sealed class DiscordEmbed
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("timestamp")]
    public string? Timestamp { get; set; }

    [JsonPropertyName("color")]
    public int? Color { get; set; }

    [JsonPropertyName("footer")]
    public DiscordEmbedFooter? Footer { get; set; }

    [JsonPropertyName("image")]
    public DiscordEmbedMedia? Image { get; set; }

    [JsonPropertyName("thumbnail")]
    public DiscordEmbedMedia? Thumbnail { get; set; }

    [JsonPropertyName("author")]
    public DiscordEmbedAuthor? Author { get; set; }

    [JsonPropertyName("fields")]
    public List<DiscordEmbedField>? Fields { get; set; }
}

public sealed class DiscordEmbedAuthor
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("icon_url")]
    public string? IconUrl { get; set; }
}

public sealed class DiscordEmbedFooter
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("icon_url")]
    public string? IconUrl { get; set; }
}

public sealed class DiscordEmbedMedia
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

public sealed class DiscordEmbedField
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;

    [JsonPropertyName("inline")]
    public bool Inline { get; set; }
}

public sealed class DiscordAllowedMentions
{
    [JsonPropertyName("parse")]
    public List<string>? Parse { get; set; }

    [JsonPropertyName("roles")]
    public List<string>? Roles { get; set; }

    [JsonPropertyName("users")]
    public List<string>? Users { get; set; }

    [JsonPropertyName("replied_user")]
    public bool? RepliedUser { get; set; }
}

public sealed class DiscordMessageResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; set; }
}

public sealed class DiscordRateLimitResponse
{
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("retry_after")]
    public double? RetryAfter { get; set; }

    [JsonPropertyName("global")]
    public bool? Global { get; set; }
}

public sealed class ExtensionStatusDto
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("initialized")]
    public bool Initialized { get; set; }

    [JsonPropertyName("activeChunks")]
    public int ActiveChunks { get; set; }

    [JsonPropertyName("webhooksLoaded")]
    public int WebhooksLoaded { get; set; }

    [JsonPropertyName("queued")]
    public long Queued { get; set; }

    [JsonPropertyName("sent")]
    public long Sent { get; set; }

    [JsonPropertyName("failed")]
    public long Failed { get; set; }

    [JsonPropertyName("rateLimited")]
    public long RateLimited { get; set; }
}

public sealed class ExtensionCallbackDto
{
    [JsonPropertyName("requestId")]
    public string? RequestId { get; set; }

    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("status")]
    public int Status { get; set; }

    [JsonPropertyName("messageId")]
    public string? MessageId { get; set; }

    [JsonPropertyName("channelId")]
    public string? ChannelId { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(DiscordWebhookPayload))]
[JsonSerializable(typeof(DiscordMessageResponse))]
[JsonSerializable(typeof(DiscordRateLimitResponse))]
[JsonSerializable(typeof(ExtensionStatusDto))]
[JsonSerializable(typeof(ExtensionCallbackDto))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class DiscordJsonContext : JsonSerializerContext
{
}
