using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using DiscordEmbedBuilder.Core;
using DiscordEmbedBuilder.Models;
using DiscordEmbedBuilder.Parsing;
using Xunit;

namespace DiscordEmbedBuilder.Tests;

public class DiscordEmbedBuilderTests
{
    private const string SampleWebhookPair = "123456789012345678/abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    [Fact]
    public void SqfParser_ParsesNestedArraysEscapedQuotesAndLegacySentinel()
    {
        string raw = $"[[\"Hello \"\"Arma\"\"\", \"\u0001\", \"https://arma3.com\", \"00FF00\", true, nil, 42.5, [[\"F1\", \"V1\", true]]]]";
        SqfValue root = SqfParser.Parse(raw);

        Assert.Equal(SqfValueKind.Array, root.Kind);
        var embed = root.AsArray()[0].AsArray();
        Assert.Equal("Hello \"Arma\"", embed[0].AsString());
        Assert.Equal(string.Empty, embed[1].AsString());
        Assert.Equal("https://arma3.com", embed[2].AsString());
        Assert.True(embed[4].AsBool());
        Assert.Equal(SqfValueKind.Null, embed[5].Kind);
        Assert.Equal(42.5, embed[6].NumberValue, 5);
        Assert.Single(embed[7].AsArray());
    }

    [Fact]
    public void PayloadBuilder_BuildsFromLegacy6ArgsAndEnforcesLimits()
    {
        string longContent = new string('A', 2500);
        string rawEmbeds = "[[\"Title\",\"Desc\",\"https://arma3.com\",\"#00FF00\",true,\"https://arma3.com/t.png\",\"https://arma3.com/i.png\",[\"Author\",\"https://arma3.com\",\"https://arma3.com/a.png\"],[\"Footer\",\"https://arma3.com/f.png\"],[[\"FieldA\",\"ValA\",true],[\"FieldB\",\"ValB\",false]]]]";
        string[] args =
        {
            $"\"{SampleWebhookPair}\"",
            $"\"{longContent}\"",
            "\"FLX Bot\"",
            "\"https://arma3.com/avatar.png\"",
            "false",
            rawEmbeds
        };

        BuiltWebhookRequest built = PayloadBuilder.BuildFromLegacyArgs(args);
        Assert.Equal(PayloadBuilder.MaxContentLength, built.Payload.Content!.Length);
        Assert.EndsWith("...", built.Payload.Content);
        Assert.Equal("FLX Bot", built.Payload.Username);
        Assert.Single(built.Payload.Embeds!);

        var embed = built.Payload.Embeds![0];
        Assert.Equal("Title", embed.Title);
        Assert.Equal(0x00FF00, embed.Color);
        Assert.NotNull(embed.Timestamp);
        Assert.Equal("Author", embed.Author!.Name);
        Assert.Equal("Footer", embed.Footer!.Text);
        Assert.Equal(2, embed.Fields!.Count);
        Assert.True(embed.Fields[0].Inline);
        Assert.False(embed.Fields[1].Inline);
    }

    [Fact]
    public void PayloadBuilder_ParsesModernJsonWithDiscord2026FeaturesAndBudget()
    {
        var bigEmbeds = new List<object>();
        for (int i = 0; i < 12; i++)
        {
            bigEmbeds.Add(new
            {
                title = $"Embed {i}",
                description = new string('X', 1200),
                color = i % 2 == 0 ? "#0F0" : "0x112233",
                timestamp = true
            });
        }

        string json = JsonSerializer.Serialize(new
        {
            content = "Server live",
            username = "FLX RPG",
            threadId = "987654321098765432",
            threadName = "Live Telemetry",
            appliedTags = new[] { "111222333444555666" },
            suppressNotifications = true,
            wait = true,
            allowedMentions = new { parse = Array.Empty<string>() },
            embeds = bigEmbeds
        });

        BuiltWebhookRequest built = PayloadBuilder.BuildFromJson(json);
        Assert.Equal("987654321098765432", built.ThreadId);
        Assert.True(built.WaitForResponse);
        Assert.Equal(PayloadBuilder.FlagSuppressNotifications, built.Payload.Flags);
        Assert.Equal("Live Telemetry", built.Payload.ThreadName);
        Assert.NotNull(built.Payload.AllowedMentions);
        Assert.Empty(built.Payload.AllowedMentions!.Parse!);

        BuiltWebhookRequest sanitized = PayloadBuilder.BuildFromJson("{\"username\":\"Discord Clyde Bot\",\"content\":\"hi\"}");
        Assert.DoesNotContain("discord", sanitized.Payload.Username!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("clyde", sanitized.Payload.Username!, StringComparison.OrdinalIgnoreCase);

        Assert.NotNull(built.Payload.Embeds);
        Assert.True(built.Payload.Embeds!.Count <= PayloadBuilder.MaxEmbeds);

        int totalChars = built.Payload.Embeds.Sum(e =>
            (e.Title?.Length ?? 0)
            + (e.Description?.Length ?? 0)
            + (e.Author?.Name.Length ?? 0)
            + (e.Footer?.Text.Length ?? 0)
            + (e.Fields?.Sum(f => f.Name.Length + f.Value.Length) ?? 0));
        Assert.True(totalChars <= PayloadBuilder.MaxTotalEmbedCharacters);
    }

    [Fact]
    public void WebhookRegistry_ResolvesAliasesAndBlocksSsrf()
    {
        var registry = new WebhookRegistry();
        string tempFile = Path.Combine(Path.GetTempPath(), $"deb_wh_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, $$"""
            {
              "logEnabled": false,
              "webhooks": {
                "admin": "https://canary.discord.com/api/webhooks/{{SampleWebhookPair}}?thread_id=555555555555555555&wait=true"
              }
            }
            """);

            Assert.Equal(1, registry.LoadFromDisk(tempFile));
            Assert.True(registry.TryResolve("admin", out var resolved, out _));
            Assert.NotNull(resolved);
            Assert.Equal("555555555555555555", resolved!.DefaultThreadId);
            Assert.True(resolved.DefaultWait);
            Assert.StartsWith("https://canary.discord.com/api/webhooks/123456789012345678/", resolved.BaseUrl);

            Assert.False(registry.TryResolve("https://evil.example/api/webhooks/" + SampleWebhookPair, out _, out var ssrfErr));
            Assert.Contains("Disallowed webhook host", ssrfErr);

            Assert.False(registry.TryResolve("http://discord.com/api/webhooks/" + SampleWebhookPair, out _, out var httpErr));
            Assert.Contains("HTTPS", httpErr);

            Assert.False(registry.TryResolve("../etc/passwd", out _, out _));
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            ExtensionLogger.Enabled = true;
        }
    }

    [Fact]
    public async Task Runtime_EnforcesAuthRetries429AndHandlesEditDeleteChunking()
    {
        var requests = new ConcurrentQueue<(HttpMethod Method, string Url, string Body)>();
        int sendAttempt = 0;

        using var handler = new StubHttpHandler((req, body) =>
        {
            requests.Enqueue((req.Method, req.RequestUri!.ToString(), body));
            if (req.Method == HttpMethod.Post && Interlocked.Increment(ref sendAttempt) == 1)
            {
                var rl = new HttpResponseMessage((HttpStatusCode)429)
                {
                    Content = new StringContent("{\"message\":\"You are being rate limited.\",\"retry_after\":0.02,\"global\":false}", Encoding.UTF8, "application/json")
                };
                return rl;
            }

            if (req.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":\"999888777666555444\",\"channel_id\":\"111222333444555666\"}", Encoding.UTF8, "application/json")
            };
        });

        using var runtime = new ExtensionRuntime(handler);
        string key = runtime.HandleCommand("init");
        Assert.False(string.IsNullOrEmpty(key));
        Assert.Equal(string.Empty, runtime.HandleCommand("init"));

        var callbacks = new ConcurrentQueue<(string Func, string Data)>();
        runtime.RegisterCallback((name, fn, data) =>
        {
            callbacks.Enqueue((fn, data));
            return 0;
        });

        runtime.HandleCommandArgs("ping", new[] { "\"wrong_key\"" }, out int unauthCode);
        Assert.Equal(401, unauthCode);

        string payloadJson = "{\"content\":\"Chunked test\",\"wait\":true}";
        runtime.HandleCommandArgs("chunk_begin", new[] { $"\"{key}\"", "\"tx1\"", $"\"{SampleWebhookPair}\"", "\"send\"" }, out int c1);
        runtime.HandleCommandArgs("chunk_part", new[] { $"\"{key}\"", "\"tx1\"", $"\"{payloadJson.Substring(0, 12).Replace("\"", "\"\"")}\"" }, out int c2);
        runtime.HandleCommandArgs("chunk_part", new[] { $"\"{key}\"", "\"tx1\"", $"\"{payloadJson.Substring(12).Replace("\"", "\"\"")}\"" }, out int c3);
        runtime.HandleCommandArgs("chunk_commit", new[] { $"\"{key}\"", "\"tx1\"", "\"req_1\"" }, out int c4);
        Assert.Equal(0, c1 | c2 | c3 | c4);

        runtime.HandleCommandArgs("edit", new[] { $"\"{key}\"", $"\"{SampleWebhookPair}\"", "\"999888777666555444\"", "\"{\"\"content\"\":\"\"Updated\"\"}\"", "\"\"", "\"req_2\"" }, out int editCode);
        Assert.Equal(0, editCode);

        runtime.HandleCommandArgs("delete", new[] { $"\"{key}\"", $"\"{SampleWebhookPair}\"", "\"999888777666555444\"", "\"\"", "\"req_3\"" }, out int delCode);
        Assert.Equal(0, delCode);

        await runtime.Client.DrainAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, runtime.Client.RateLimitedCount);
        Assert.Equal(3, runtime.Client.SentCount);
        Assert.Equal(0, runtime.Client.FailedCount);
        Assert.Equal(4, requests.Count);

        var cbList = callbacks.ToArray();
        Assert.Equal(3, cbList.Length);
        Assert.Contains(cbList, c => c.Func == "sent" && c.Data.Contains("999888777666555444") && c.Data.Contains("req_1"));
        Assert.Contains(cbList, c => c.Func == "edited" && c.Data.Contains("req_2"));
        Assert.Contains(cbList, c => c.Func == "deleted" && c.Data.Contains("req_3"));
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _responder;

        public StubHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : string.Empty;
            return _responder(request, body);
        }
    }
}
