using System.Globalization;
using System.Text.Json;
using DiscordEmbedBuilder.Core;
using DiscordEmbedBuilder.Models;

namespace DiscordEmbedBuilder.Parsing;

public static class PayloadBuilder
{
    public const int MaxContentLength = 2000;
    public const int MaxUsernameLength = 80;
    public const int MaxThreadNameLength = 100;
    public const int MaxEmbeds = 10;
    public const int MaxFieldsPerEmbed = 25;
    public const int MaxTitleLength = 256;
    public const int MaxDescriptionLength = 4096;
    public const int MaxAuthorNameLength = 256;
    public const int MaxFooterTextLength = 2048;
    public const int MaxFieldNameLength = 256;
    public const int MaxFieldValueLength = 1024;
    public const int MaxTotalEmbedCharacters = 6000;

    public const int FlagSuppressEmbeds = 1 << 2;
    public const int FlagSuppressNotifications = 1 << 12;

    public static BuiltWebhookRequest BuildFromLegacyArgs(string[] rawArgs)
    {
        if (rawArgs.Length != 6)
        {
            throw new ArgumentException("Legacy webhook send requires exactly 6 arguments.");
        }

        string content = CleanText(ExtensionRuntime.UnquoteSqfArg(rawArgs[1]));
        string username = CleanText(ExtensionRuntime.UnquoteSqfArg(rawArgs[2]));
        string avatarUrl = CleanText(ExtensionRuntime.UnquoteSqfArg(rawArgs[3]));
        bool tts = ParseBoolString(ExtensionRuntime.UnquoteSqfArg(rawArgs[4]));
        string rawEmbeds = rawArgs[5]?.Trim() ?? string.Empty;

        var embeds = new List<DiscordEmbed>();
        if (!string.IsNullOrEmpty(rawEmbeds) && rawEmbeds != "[]")
        {
            if (rawEmbeds.StartsWith("{", StringComparison.Ordinal) || rawEmbeds.StartsWith("[{", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(rawEmbeds);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var elem in doc.RootElement.EnumerateArray())
                    {
                        var parsed = ParseJsonEmbed(elem);
                        if (parsed != null) embeds.Add(parsed);
                    }
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var parsed = ParseJsonEmbed(doc.RootElement);
                    if (parsed != null) embeds.Add(parsed);
                }
            }
            else
            {
                SqfValue parsedSqf = SqfParser.Parse(rawEmbeds);
                foreach (SqfValue item in parsedSqf.AsArray())
                {
                    var embed = ParseSqfEmbed(item);
                    if (embed != null) embeds.Add(embed);
                }
            }
        }

        var payload = FinalizePayload(
            content: content,
            username: username,
            avatarUrl: avatarUrl,
            tts: tts,
            embeds: embeds,
            allowedMentions: null,
            flags: null,
            threadName: null,
            appliedTags: null);

        return new BuiltWebhookRequest(payload, ThreadId: null, WaitForResponse: false);
    }

    public static BuiltWebhookRequest BuildFromJson(string jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText))
        {
            throw new ArgumentException("JSON webhook payload cannot be empty.");
        }

        using var doc = JsonDocument.Parse(jsonText);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Webhook JSON payload must be an object.");
        }

        JsonElement root = doc.RootElement;
        string content = CleanText(GetString(root, "content", "message") ?? string.Empty);
        string username = CleanText(GetString(root, "username") ?? string.Empty);
        string avatarUrl = CleanText(GetString(root, "avatar_url", "avatarUrl", "avatar") ?? string.Empty);
        bool tts = GetBool(root, "tts") ?? false;
        string? threadId = CleanOptional(GetString(root, "thread_id", "threadId"));
        string? threadName = CleanOptional(GetString(root, "thread_name", "threadName"));
        bool wait = GetBool(root, "wait") ?? false;

        int? flags = GetInt(root, "flags");
        if (GetBool(root, "suppress_embeds", "suppressEmbeds") == true)
        {
            flags = (flags ?? 0) | FlagSuppressEmbeds;
        }
        if (GetBool(root, "suppress_notifications", "suppressNotifications", "silent") == true)
        {
            flags = (flags ?? 0) | FlagSuppressNotifications;
        }

        List<string>? appliedTags = null;
        if (TryGetProperty(root, out var tagsElem, "applied_tags", "appliedTags") && tagsElem.ValueKind == JsonValueKind.Array)
        {
            appliedTags = new List<string>();
            foreach (var t in tagsElem.EnumerateArray())
            {
                string? tag = t.ValueKind == JsonValueKind.String ? t.GetString() : t.ToString();
                if (!string.IsNullOrWhiteSpace(tag)) appliedTags.Add(tag.Trim());
            }
            if (appliedTags.Count == 0) appliedTags = null;
        }

        DiscordAllowedMentions? allowedMentions = ParseAllowedMentions(root);

        var embeds = new List<DiscordEmbed>();
        if (TryGetProperty(root, out var embedsElem, "embeds") && embedsElem.ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in embedsElem.EnumerateArray())
            {
                var embed = elem.ValueKind == JsonValueKind.Array
                    ? ParseJsonArrayEmbed(elem)
                    : ParseJsonEmbed(elem);
                if (embed != null) embeds.Add(embed);
            }
        }

        var payload = FinalizePayload(
            content: content,
            username: username,
            avatarUrl: avatarUrl,
            tts: tts,
            embeds: embeds,
            allowedMentions: allowedMentions,
            flags: flags,
            threadName: threadName,
            appliedTags: appliedTags);

        return new BuiltWebhookRequest(payload, threadId, wait);
    }

    public static string SerializePayload(DiscordWebhookPayload payload)
    {
        return JsonSerializer.Serialize(payload, DiscordJsonContext.Default.DiscordWebhookPayload);
    }

    private static string? SanitizeUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return null;
        string cleaned = username.Trim();
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "discord", "D\u200Biscord", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, "clyde", "C\u200Blyde", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        cleaned = Truncate(cleaned, MaxUsernameLength).Trim();
        return cleaned.Length < 2 ? null : cleaned;
    }

    private static DiscordWebhookPayload FinalizePayload(
        string content,
        string username,
        string avatarUrl,
        bool tts,
        List<DiscordEmbed> embeds,
        DiscordAllowedMentions? allowedMentions,
        int? flags,
        string? threadName,
        List<string>? appliedTags)
    {
        string? finalContent = string.IsNullOrEmpty(content) ? null : Truncate(content, MaxContentLength);
        string? finalUser = SanitizeUsername(username);
        string? finalAvatar = NormalizeHttpUrl(avatarUrl);
        string? finalThreadName = string.IsNullOrWhiteSpace(threadName) ? null : Truncate(threadName.Trim(), MaxThreadNameLength);

        List<DiscordEmbed>? finalEmbeds = EnforceEmbedLimits(embeds);

        if (string.IsNullOrEmpty(finalContent) && (finalEmbeds == null || finalEmbeds.Count == 0))
        {
            throw new ArgumentException("Discord webhook payload must include non-empty content or at least one non-empty embed.");
        }

        return new DiscordWebhookPayload
        {
            Content = finalContent,
            Username = finalUser,
            AvatarUrl = finalAvatar,
            Tts = tts ? true : null,
            Embeds = finalEmbeds,
            AllowedMentions = allowedMentions,
            Flags = flags is > 0 ? flags : null,
            ThreadName = finalThreadName,
            AppliedTags = appliedTags
        };
    }

    private static List<DiscordEmbed>? EnforceEmbedLimits(List<DiscordEmbed> rawEmbeds)
    {
        if (rawEmbeds.Count == 0) return null;

        var result = new List<DiscordEmbed>(Math.Min(rawEmbeds.Count, MaxEmbeds));
        int budget = MaxTotalEmbedCharacters;

        foreach (var src in rawEmbeds)
        {
            if (result.Count >= MaxEmbeds || budget <= 0) break;

            var embed = new DiscordEmbed
            {
                Url = NormalizeHttpUrl(src.Url),
                Color = src.Color is >= 0 and <= 0xFFFFFF ? src.Color : null,
                Timestamp = CleanOptional(src.Timestamp),
                Thumbnail = NormalizeMedia(src.Thumbnail?.Url),
                Image = NormalizeMedia(src.Image?.Url)
            };

            if (!string.IsNullOrWhiteSpace(src.Title) && budget > 0)
            {
                string t = Truncate(src.Title, Math.Min(MaxTitleLength, budget));
                embed.Title = t;
                budget -= t.Length;
            }

            if (!string.IsNullOrWhiteSpace(src.Description) && budget > 0)
            {
                string d = Truncate(src.Description, Math.Min(MaxDescriptionLength, budget));
                embed.Description = d;
                budget -= d.Length;
            }

            if (src.Author != null && !string.IsNullOrWhiteSpace(src.Author.Name) && budget > 0)
            {
                string name = Truncate(src.Author.Name, Math.Min(MaxAuthorNameLength, budget));
                embed.Author = new DiscordEmbedAuthor
                {
                    Name = name,
                    Url = NormalizeHttpUrl(src.Author.Url),
                    IconUrl = NormalizeHttpUrl(src.Author.IconUrl)
                };
                budget -= name.Length;
            }

            if (src.Footer != null && !string.IsNullOrWhiteSpace(src.Footer.Text) && budget > 0)
            {
                string text = Truncate(src.Footer.Text, Math.Min(MaxFooterTextLength, budget));
                embed.Footer = new DiscordEmbedFooter
                {
                    Text = text,
                    IconUrl = NormalizeHttpUrl(src.Footer.IconUrl)
                };
                budget -= text.Length;
            }

            if (src.Fields != null && src.Fields.Count > 0 && budget > 1)
            {
                var fields = new List<DiscordEmbedField>();
                foreach (var f in src.Fields)
                {
                    if (fields.Count >= MaxFieldsPerEmbed || budget < 2) break;
                    if (string.IsNullOrWhiteSpace(f.Name) || string.IsNullOrWhiteSpace(f.Value)) continue;

                    int maxName = Math.Min(MaxFieldNameLength, budget - 1);
                    if (maxName <= 0) break;
                    string fName = Truncate(f.Name, maxName);
                    int remainingAfterName = budget - fName.Length;
                    if (remainingAfterName <= 0) break;

                    string fVal = Truncate(f.Value, Math.Min(MaxFieldValueLength, remainingAfterName));
                    fields.Add(new DiscordEmbedField
                    {
                        Name = fName,
                        Value = fVal,
                        Inline = f.Inline
                    });
                    budget -= (fName.Length + fVal.Length);
                }
                if (fields.Count > 0) embed.Fields = fields;
            }

            if (HasAnyEmbedContent(embed))
            {
                result.Add(embed);
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static bool HasAnyEmbedContent(DiscordEmbed e)
    {
        return !string.IsNullOrWhiteSpace(e.Title)
            || !string.IsNullOrWhiteSpace(e.Description)
            || e.Author != null
            || e.Footer != null
            || e.Image != null
            || e.Thumbnail != null
            || (e.Fields != null && e.Fields.Count > 0);
    }

    private static DiscordEmbed? ParseSqfEmbed(SqfValue node)
    {
        var arr = node.AsArray();
        if (arr.Count == 0) return null;

        var embed = new DiscordEmbed
        {
            Title = CleanOptional(GetSqfString(arr, 0)),
            Description = CleanOptional(GetSqfString(arr, 1)),
            Url = NormalizeHttpUrl(GetSqfString(arr, 2)),
            Color = ParseColorFromSqf(arr.Count > 3 ? arr[3] : null),
            Timestamp = ParseTimestampFromSqf(arr.Count > 4 ? arr[4] : null),
            Thumbnail = NormalizeMedia(GetSqfString(arr, 5)),
            Image = NormalizeMedia(GetSqfString(arr, 6))
        };

        if (arr.Count > 7)
        {
            var authorArr = arr[7].AsArray();
            string authorName = GetSqfString(authorArr, 0);
            if (!string.IsNullOrWhiteSpace(authorName))
            {
                embed.Author = new DiscordEmbedAuthor
                {
                    Name = authorName,
                    Url = NormalizeHttpUrl(GetSqfString(authorArr, 1)),
                    IconUrl = NormalizeHttpUrl(GetSqfString(authorArr, 2))
                };
            }
        }

        if (arr.Count > 8)
        {
            var footerArr = arr[8].AsArray();
            string footerText = GetSqfString(footerArr, 0);
            if (!string.IsNullOrWhiteSpace(footerText))
            {
                embed.Footer = new DiscordEmbedFooter
                {
                    Text = footerText,
                    IconUrl = NormalizeHttpUrl(GetSqfString(footerArr, 1))
                };
            }
        }

        if (arr.Count > 9)
        {
            var fieldRows = arr[9].AsArray();
            if (fieldRows.Count > 0)
            {
                var fields = new List<DiscordEmbedField>();
                foreach (var fNode in fieldRows)
                {
                    var fArr = fNode.AsArray();
                    if (fArr.Count < 2) continue;
                    string fName = GetSqfString(fArr, 0);
                    string fVal = GetSqfString(fArr, 1);
                    bool fInline = fArr.Count > 2 && fArr[2].AsBool();
                    if (!string.IsNullOrWhiteSpace(fName) && !string.IsNullOrWhiteSpace(fVal))
                    {
                        fields.Add(new DiscordEmbedField { Name = fName, Value = fVal, Inline = fInline });
                    }
                }
                if (fields.Count > 0) embed.Fields = fields;
            }
        }

        return HasAnyEmbedContent(embed) ? embed : null;
    }

    private static DiscordEmbed? ParseJsonEmbed(JsonElement elem)
    {
        if (elem.ValueKind != JsonValueKind.Object) return null;

        var embed = new DiscordEmbed
        {
            Title = CleanOptional(GetString(elem, "title")),
            Description = CleanOptional(GetString(elem, "description")),
            Url = NormalizeHttpUrl(GetString(elem, "url")),
            Color = ParseColorFromJson(elem),
            Timestamp = ParseTimestampFromJson(elem),
            Thumbnail = ParseMediaFromJson(elem, "thumbnail"),
            Image = ParseMediaFromJson(elem, "image")
        };

        if (TryGetProperty(elem, out var authElem, "author"))
        {
            if (authElem.ValueKind == JsonValueKind.Object)
            {
                string? name = CleanOptional(GetString(authElem, "name"));
                if (!string.IsNullOrEmpty(name))
                {
                    embed.Author = new DiscordEmbedAuthor
                    {
                        Name = name,
                        Url = NormalizeHttpUrl(GetString(authElem, "url")),
                        IconUrl = NormalizeHttpUrl(GetString(authElem, "icon_url", "iconUrl", "image"))
                    };
                }
            }
            else if (authElem.ValueKind == JsonValueKind.Array && authElem.GetArrayLength() >= 1)
            {
                string? name = CleanOptional(GetJsonArrayString(authElem, 0));
                if (!string.IsNullOrEmpty(name))
                {
                    embed.Author = new DiscordEmbedAuthor
                    {
                        Name = name,
                        Url = NormalizeHttpUrl(GetJsonArrayString(authElem, 1)),
                        IconUrl = NormalizeHttpUrl(GetJsonArrayString(authElem, 2))
                    };
                }
            }
        }

        if (TryGetProperty(elem, out var footElem, "footer"))
        {
            if (footElem.ValueKind == JsonValueKind.Object)
            {
                string? text = CleanOptional(GetString(footElem, "text"));
                if (!string.IsNullOrEmpty(text))
                {
                    embed.Footer = new DiscordEmbedFooter
                    {
                        Text = text,
                        IconUrl = NormalizeHttpUrl(GetString(footElem, "icon_url", "iconUrl", "image"))
                    };
                }
            }
            else if (footElem.ValueKind == JsonValueKind.Array && footElem.GetArrayLength() >= 1)
            {
                string? text = CleanOptional(GetJsonArrayString(footElem, 0));
                if (!string.IsNullOrEmpty(text))
                {
                    embed.Footer = new DiscordEmbedFooter
                    {
                        Text = text,
                        IconUrl = NormalizeHttpUrl(GetJsonArrayString(footElem, 1))
                    };
                }
            }
        }

        if (TryGetProperty(elem, out var fieldsElem, "fields") && fieldsElem.ValueKind == JsonValueKind.Array)
        {
            var fields = new List<DiscordEmbedField>();
            foreach (var f in fieldsElem.EnumerateArray())
            {
                if (f.ValueKind == JsonValueKind.Object)
                {
                    string? fName = CleanOptional(GetString(f, "name", "title"));
                    string? fVal = CleanOptional(GetString(f, "value", "content"));
                    bool fInline = GetBool(f, "inline") ?? false;
                    if (!string.IsNullOrEmpty(fName) && !string.IsNullOrEmpty(fVal))
                    {
                        fields.Add(new DiscordEmbedField { Name = fName, Value = fVal, Inline = fInline });
                    }
                }
                else if (f.ValueKind == JsonValueKind.Array && f.GetArrayLength() >= 2)
                {
                    string? fName = CleanOptional(GetJsonArrayString(f, 0));
                    string? fVal = CleanOptional(GetJsonArrayString(f, 1));
                    bool fInline = f.GetArrayLength() > 2 && ReadJsonBool(f[2]);
                    if (!string.IsNullOrEmpty(fName) && !string.IsNullOrEmpty(fVal))
                    {
                        fields.Add(new DiscordEmbedField { Name = fName, Value = fVal, Inline = fInline });
                    }
                }
            }
            if (fields.Count > 0) embed.Fields = fields;
        }

        return HasAnyEmbedContent(embed) ? embed : null;
    }

    private static DiscordEmbed? ParseJsonArrayEmbed(JsonElement arr)
    {
        if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0) return null;
        int len = arr.GetArrayLength();

        var embed = new DiscordEmbed
        {
            Title = CleanOptional(GetJsonArrayString(arr, 0)),
            Description = CleanOptional(GetJsonArrayString(arr, 1)),
            Url = NormalizeHttpUrl(GetJsonArrayString(arr, 2)),
            Color = len > 3 ? ParseColorElement(arr[3]) : null,
            Timestamp = len > 4 ? ParseTimestampElement(arr[4]) : null,
            Thumbnail = NormalizeMedia(GetJsonArrayString(arr, 5)),
            Image = NormalizeMedia(GetJsonArrayString(arr, 6))
        };

        if (len > 7 && arr[7].ValueKind == JsonValueKind.Array && arr[7].GetArrayLength() >= 1)
        {
            string? name = CleanOptional(GetJsonArrayString(arr[7], 0));
            if (!string.IsNullOrEmpty(name))
            {
                embed.Author = new DiscordEmbedAuthor
                {
                    Name = name,
                    Url = NormalizeHttpUrl(GetJsonArrayString(arr[7], 1)),
                    IconUrl = NormalizeHttpUrl(GetJsonArrayString(arr[7], 2))
                };
            }
        }

        if (len > 8 && arr[8].ValueKind == JsonValueKind.Array && arr[8].GetArrayLength() >= 1)
        {
            string? text = CleanOptional(GetJsonArrayString(arr[8], 0));
            if (!string.IsNullOrEmpty(text))
            {
                embed.Footer = new DiscordEmbedFooter
                {
                    Text = text,
                    IconUrl = NormalizeHttpUrl(GetJsonArrayString(arr[8], 1))
                };
            }
        }

        if (len > 9 && arr[9].ValueKind == JsonValueKind.Array)
        {
            var fields = new List<DiscordEmbedField>();
            foreach (var f in arr[9].EnumerateArray())
            {
                if (f.ValueKind != JsonValueKind.Array || f.GetArrayLength() < 2) continue;
                string? fName = CleanOptional(GetJsonArrayString(f, 0));
                string? fVal = CleanOptional(GetJsonArrayString(f, 1));
                bool fInline = f.GetArrayLength() > 2 && ReadJsonBool(f[2]);
                if (!string.IsNullOrEmpty(fName) && !string.IsNullOrEmpty(fVal))
                {
                    fields.Add(new DiscordEmbedField { Name = fName, Value = fVal, Inline = fInline });
                }
            }
            if (fields.Count > 0) embed.Fields = fields;
        }

        return HasAnyEmbedContent(embed) ? embed : null;
    }

    private static DiscordAllowedMentions? ParseAllowedMentions(JsonElement root)
    {
        if (!TryGetProperty(root, out var am, "allowed_mentions", "allowedMentions") || am.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var result = new DiscordAllowedMentions();
        if (TryGetProperty(am, out var parseElem, "parse") && parseElem.ValueKind == JsonValueKind.Array)
        {
            result.Parse = parseElem.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()))
                .Select(e => e.GetString()!.Trim().ToLowerInvariant())
                .ToList();
        }
        if (TryGetProperty(am, out var rolesElem, "roles") && rolesElem.ValueKind == JsonValueKind.Array)
        {
            result.Roles = rolesElem.EnumerateArray()
                .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim())
                .ToList();
        }
        if (TryGetProperty(am, out var usersElem, "users") && usersElem.ValueKind == JsonValueKind.Array)
        {
            result.Users = usersElem.EnumerateArray()
                .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim())
                .ToList();
        }
        result.RepliedUser = GetBool(am, "replied_user", "repliedUser");
        return result;
    }

    public static int? ParseColorString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim();

        if (s.StartsWith("#", StringComparison.Ordinal))
        {
            s = s.Substring(1);
            return ParseHexColor(s);
        }

        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            s = s.Substring(2);
            return ParseHexColor(s);
        }

        if (s.Length == 6 && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex6))
        {
            return Math.Clamp(hex6, 0, 0xFFFFFF);
        }

        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dec) && dec >= 0 && dec <= 0xFFFFFF)
        {
            return dec;
        }

        return ParseHexColor(s);
    }

    private static int? ParseHexColor(string hex)
    {
        if (hex.Length == 3)
        {
            hex = $"{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
        }
        if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int val))
        {
            return Math.Clamp(val, 0, 0xFFFFFF);
        }
        return null;
    }

    private static int? ParseColorFromSqf(SqfValue? val)
    {
        if (val == null || val.Kind == SqfValueKind.Null) return null;
        if (val.Kind == SqfValueKind.Number)
        {
            int dec = (int)Math.Round(val.NumberValue);
            return dec is >= 0 and <= 0xFFFFFF ? dec : null;
        }
        if (val.Kind == SqfValueKind.Array)
        {
            var a = val.AsArray();
            if (a.Count >= 3 && a[0].Kind == SqfValueKind.Number && a[1].Kind == SqfValueKind.Number && a[2].Kind == SqfValueKind.Number)
            {
                return RgbToInt(a[0].NumberValue, a[1].NumberValue, a[2].NumberValue);
            }
            return null;
        }
        return ParseColorString(val.AsString());
    }

    private static int? ParseColorFromJson(JsonElement obj)
    {
        if (!TryGetProperty(obj, out var elem, "color", "colour")) return null;
        return ParseColorElement(elem);
    }

    private static int? ParseColorElement(JsonElement elem)
    {
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out int dec))
        {
            return dec is >= 0 and <= 0xFFFFFF ? dec : null;
        }
        if (elem.ValueKind == JsonValueKind.String)
        {
            return ParseColorString(elem.GetString());
        }
        if (elem.ValueKind == JsonValueKind.Array && elem.GetArrayLength() >= 3)
        {
            if (elem[0].TryGetDouble(out double r) && elem[1].TryGetDouble(out double g) && elem[2].TryGetDouble(out double b))
            {
                return RgbToInt(r, g, b);
            }
        }
        return null;
    }

    private static int RgbToInt(double r, double g, double b)
    {
        bool normalized = r <= 1.0 && g <= 1.0 && b <= 1.0 && (r < 1.0 || g < 1.0 || b < 1.0 || (r >= 0 && g >= 0 && b >= 0));
        int ri = Math.Clamp((int)Math.Round(normalized ? r * 255.0 : r), 0, 255);
        int gi = Math.Clamp((int)Math.Round(normalized ? g * 255.0 : g), 0, 255);
        int bi = Math.Clamp((int)Math.Round(normalized ? b * 255.0 : b), 0, 255);
        return (ri << 16) | (gi << 8) | bi;
    }

    private static string? ParseTimestampFromSqf(SqfValue? val)
    {
        if (val == null || val.Kind == SqfValueKind.Null) return null;
        if (val.Kind == SqfValueKind.Bool || val.Kind == SqfValueKind.Number)
        {
            return val.AsBool() ? DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) : null;
        }
        string s = CleanText(val.AsString());
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        }
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)
            ? dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            : null;
    }

    private static string? ParseTimestampFromJson(JsonElement obj)
    {
        if (!TryGetProperty(obj, out var elem, "timestamp", "useTimestamp", "use_timestamp")) return null;
        return ParseTimestampElement(elem);
    }

    private static string? ParseTimestampElement(JsonElement elem)
    {
        if (elem.ValueKind == JsonValueKind.True)
        {
            return DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        }
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out double d) && Math.Abs(d) > double.Epsilon)
        {
            return DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        }
        if (elem.ValueKind == JsonValueKind.String)
        {
            string? s = CleanOptional(elem.GetString());
            if (string.IsNullOrEmpty(s)) return null;
            if (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("now", StringComparison.OrdinalIgnoreCase))
            {
                return DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            }
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
            {
                return dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }
        }
        return null;
    }

    private static DiscordEmbedMedia? ParseMediaFromJson(JsonElement obj, string propName)
    {
        if (!TryGetProperty(obj, out var elem, propName)) return null;
        if (elem.ValueKind == JsonValueKind.String)
        {
            return NormalizeMedia(elem.GetString());
        }
        if (elem.ValueKind == JsonValueKind.Object)
        {
            return NormalizeMedia(GetString(elem, "url"));
        }
        return null;
    }

    private static DiscordEmbedMedia? NormalizeMedia(string? rawUrl)
    {
        string? url = NormalizeHttpUrl(rawUrl);
        return url != null ? new DiscordEmbedMedia { Url = url } : null;
    }

    internal static string? NormalizeHttpUrl(string? raw)
    {
        string? clean = CleanOptional(raw);
        if (string.IsNullOrEmpty(clean)) return null;
        if (Uri.TryCreate(clean, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            return uri.AbsoluteUri;
        }
        return null;
    }

    private static string GetSqfString(List<SqfValue> arr, int idx)
    {
        if (idx < 0 || idx >= arr.Count) return string.Empty;
        return CleanText(arr[idx].AsString());
    }

    private static string? GetJsonArrayString(JsonElement arr, int idx)
    {
        if (idx < 0 || idx >= arr.GetArrayLength()) return null;
        var el = arr[idx];
        return el.ValueKind == JsonValueKind.String ? CleanText(el.GetString() ?? string.Empty) : null;
    }

    private static bool TryGetProperty(JsonElement obj, out JsonElement value, params string[] names)
    {
        foreach (string name in names)
        {
            if (obj.TryGetProperty(name, out value))
            {
                return true;
            }
        }

        foreach (var prop in obj.EnumerateObject())
        {
            foreach (string name in names)
            {
                if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement obj, params string[] names)
    {
        if (!TryGetProperty(obj, out var elem, names)) return null;
        return elem.ValueKind switch
        {
            JsonValueKind.String => elem.GetString(),
            JsonValueKind.Number => elem.GetRawText(),
            _ => null
        };
    }

    private static bool? GetBool(JsonElement obj, params string[] names)
    {
        if (!TryGetProperty(obj, out var elem, names)) return null;
        return ReadJsonBool(elem);
    }

    private static bool ReadJsonBool(JsonElement elem) => elem.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => elem.TryGetDouble(out double d) && Math.Abs(d) > double.Epsilon,
        JsonValueKind.String => ParseBoolString(elem.GetString()),
        _ => false
    };

    private static int? GetInt(JsonElement obj, params string[] names)
    {
        if (!TryGetProperty(obj, out var elem, names)) return null;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out int v)) return v;
        if (elem.ValueKind == JsonValueKind.String && int.TryParse(elem.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s)) return s;
        return null;
    }

    private static bool ParseBoolString(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
    }

    private static string CleanText(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        string cleaned = SqfValue.SanitizeLegacySentinel(input);
        return cleaned.Replace("\r\n", "\n");
    }

    private static string? CleanOptional(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string cleaned = CleanText(input);
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    private static string Truncate(string text, int maxLen)
    {
        if (text.Length <= maxLen) return text;
        if (maxLen <= 3) return text.Substring(0, maxLen);
        return text.Substring(0, maxLen - 3) + "...";
    }
}
