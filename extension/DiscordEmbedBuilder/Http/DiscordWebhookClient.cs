using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DiscordEmbedBuilder.Core;
using DiscordEmbedBuilder.Models;

namespace DiscordEmbedBuilder.Http;

public enum WebhookAction
{
    Send,
    Edit,
    Delete
}

public sealed record WebhookJob(
    WebhookAction Action,
    ResolvedWebhook Webhook,
    string Url,
    string? JsonBody,
    string? RequestId);

public sealed class DiscordWebhookClient : IDisposable
{
    private const int MaxQueuePerWebhook = 256;
    private const int MaxAttempts = 4;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly Action<ExtensionCallbackDto>? _onComplete;
    private readonly ConcurrentDictionary<string, BucketWorker> _workers = new(StringComparer.OrdinalIgnoreCase);

    private long _queuedCount;
    private long _sentCount;
    private long _failedCount;
    private long _rateLimitedCount;
    private bool _disposed;

    public long QueuedCount => Interlocked.Read(ref _queuedCount);
    public long SentCount => Interlocked.Read(ref _sentCount);
    public long FailedCount => Interlocked.Read(ref _failedCount);
    public long RateLimitedCount => Interlocked.Read(ref _rateLimitedCount);

    public DiscordWebhookClient(HttpMessageHandler? customHandler = null, Action<ExtensionCallbackDto>? onComplete = null)
    {
        _onComplete = onComplete;
        if (customHandler != null)
        {
            _httpClient = new HttpClient(customHandler, disposeHandler: false);
            _ownsClient = true;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _httpClient = new HttpClient(handler, disposeHandler: true);
            _ownsClient = true;
        }

        _httpClient.Timeout = TimeSpan.FromSeconds(15);
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"SQFDiscordEmbedBuilder/{NativeEntry.ExtensionVersion}");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public bool Enqueue(WebhookJob job)
    {
        if (_disposed) return false;

        BucketWorker worker = _workers.GetOrAdd(job.Webhook.BucketKey, _ => new BucketWorker(this));
        Interlocked.Increment(ref _queuedCount);
        return worker.Enqueue(job);
    }

    public async Task<ExtensionCallbackDto> ExecuteAsync(WebhookJob job, CancellationToken cancellationToken = default)
    {
        string actionName = job.Action switch
        {
            WebhookAction.Edit => "edited",
            WebhookAction.Delete => "deleted",
            _ => "sent"
        };

        int lastStatus = 0;
        string? lastError = null;

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var req = BuildHttpRequest(job);
                using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
                lastStatus = (int)resp.StatusCode;
                string body = resp.Content != null
                    ? await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                    : string.Empty;

                if (resp.IsSuccessStatusCode)
                {
                    Interlocked.Increment(ref _sentCount);
                    string? msgId = null;
                    string? chanId = null;
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        TryParseMessageResponse(body, out msgId, out chanId);
                    }

                    TimeSpan? proactiveDelay = ReadProactiveRateLimitDelay(resp);
                    if (proactiveDelay.HasValue && proactiveDelay.Value > TimeSpan.Zero)
                    {
                        await Task.Delay(ClampDelay(proactiveDelay.Value), cancellationToken).ConfigureAwait(false);
                    }

                    return new ExtensionCallbackDto
                    {
                        RequestId = job.RequestId,
                        Action = actionName,
                        Ok = true,
                        Status = lastStatus,
                        MessageId = msgId,
                        ChannelId = chanId
                    };
                }

                if (resp.StatusCode == (HttpStatusCode)429)
                {
                    Interlocked.Increment(ref _rateLimitedCount);
                    TimeSpan delay = ReadRateLimitRetryAfter(resp, body);
                    ExtensionLogger.Warn($"Rate limited (429) on webhook {job.Webhook.MaskedLabel}; retrying in {delay.TotalMilliseconds:F0}ms (attempt {attempt}/{MaxAttempts}).");
                    if (attempt < MaxAttempts)
                    {
                        await Task.Delay(ClampDelay(delay), cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    lastError = $"Rate limited after {MaxAttempts} attempts.";
                    break;
                }

                if (lastStatus >= 500 && attempt < MaxAttempts)
                {
                    TimeSpan backoff = TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt - 1));
                    ExtensionLogger.Warn($"Discord returned HTTP {lastStatus} on {job.Webhook.MaskedLabel}; retrying in {backoff.TotalMilliseconds:F0}ms.");
                    await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                lastError = ExtractDiscordError(lastStatus, body);
                ExtensionLogger.Error($"Discord rejected {job.Action} for {job.Webhook.MaskedLabel}: {lastError}");
                break;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lastError = "Request cancelled.";
                break;
            }
            catch (Exception ex)
            {
                lastError = $"{ex.GetType().Name}: {ex.Message}";
                if (attempt < MaxAttempts)
                {
                    TimeSpan backoff = TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt - 1));
                    ExtensionLogger.Warn($"Transient error on {job.Webhook.MaskedLabel} ({lastError}); retrying in {backoff.TotalMilliseconds:F0}ms.");
                    await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                ExtensionLogger.Error($"Failed {job.Action} for {job.Webhook.MaskedLabel} after {MaxAttempts} attempts.", ex);
            }
        }

        Interlocked.Increment(ref _failedCount);
        return new ExtensionCallbackDto
        {
            RequestId = job.RequestId,
            Action = "error",
            Ok = false,
            Status = lastStatus,
            Error = lastError ?? "Unknown webhook delivery error."
        };
    }

    public async Task DrainAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (_workers.Values.All(w => w.IsIdle))
            {
                return;
            }
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var w in _workers.Values)
        {
            w.Complete();
        }
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }

    private void DispatchCompletion(ExtensionCallbackDto result)
    {
        _onComplete?.Invoke(result);
    }

    private static HttpRequestMessage BuildHttpRequest(WebhookJob job)
    {
        HttpMethod method = job.Action switch
        {
            WebhookAction.Edit => HttpMethod.Patch,
            WebhookAction.Delete => HttpMethod.Delete,
            _ => HttpMethod.Post
        };

        var req = new HttpRequestMessage(method, job.Url);
        if (job.Action != WebhookAction.Delete && job.JsonBody != null)
        {
            req.Content = new StringContent(job.JsonBody, Encoding.UTF8, "application/json");
        }
        return req;
    }

    private static void TryParseMessageResponse(string body, out string? messageId, out string? channelId)
    {
        messageId = null;
        channelId = null;
        try
        {
            var parsed = JsonSerializer.Deserialize(body, DiscordJsonContext.Default.DiscordMessageResponse);
            if (parsed != null)
            {
                messageId = parsed.Id;
                channelId = parsed.ChannelId;
            }
        }
        catch
        {
        }
    }

    private static TimeSpan? ReadProactiveRateLimitDelay(HttpResponseMessage resp)
    {
        if (!resp.Headers.TryGetValues("X-RateLimit-Remaining", out var remVals)) return null;
        string? remStr = remVals.FirstOrDefault();
        if (!int.TryParse(remStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int remaining) || remaining > 0)
        {
            return null;
        }

        if (resp.Headers.TryGetValues("X-RateLimit-Reset-After", out var resetVals)
            && double.TryParse(resetVals.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(50);
        }

        return null;
    }

    private static TimeSpan ReadRateLimitRetryAfter(HttpResponseMessage resp, string body)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                var rl = JsonSerializer.Deserialize(body, DiscordJsonContext.Default.DiscordRateLimitResponse);
                if (rl?.RetryAfter is > 0)
                {
                    return TimeSpan.FromSeconds(rl.RetryAfter.Value) + TimeSpan.FromMilliseconds(50);
                }
            }
            catch
            {
            }
        }

        if (resp.Headers.RetryAfter != null)
        {
            if (resp.Headers.RetryAfter.Delta.HasValue && resp.Headers.RetryAfter.Delta.Value > TimeSpan.Zero)
            {
                return resp.Headers.RetryAfter.Delta.Value + TimeSpan.FromMilliseconds(50);
            }
            if (resp.Headers.RetryAfter.Date.HasValue)
            {
                TimeSpan delta = resp.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow;
                if (delta > TimeSpan.Zero) return delta + TimeSpan.FromMilliseconds(50);
            }
        }

        if (resp.Headers.TryGetValues("X-RateLimit-Reset-After", out var resetVals)
            && double.TryParse(resetVals.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(50);
        }

        return TimeSpan.FromSeconds(1);
    }

    private static TimeSpan ClampDelay(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero) return TimeSpan.Zero;
        return delay > MaxRetryDelay ? MaxRetryDelay : delay;
    }

    private static string ExtractDiscordError(int status, string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return $"HTTP {status}";
        }

        string trimmed = body.Trim();
        if (trimmed.Length > 320) trimmed = trimmed.Substring(0, 320) + "...";
        return $"HTTP {status}: {trimmed}";
    }

    private sealed class BucketWorker
    {
        private readonly DiscordWebhookClient _owner;
        private readonly Channel<WebhookJob> _channel;
        private int _inFlight;

        public bool IsIdle => Volatile.Read(ref _inFlight) == 0 && _channel.Reader.Count == 0;

        public BucketWorker(DiscordWebhookClient owner)
        {
            _owner = owner;
            _channel = Channel.CreateBounded<WebhookJob>(new BoundedChannelOptions(MaxQueuePerWebhook)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest
            });

            _ = Task.Run(ProcessLoopAsync);
        }

        public bool Enqueue(WebhookJob job)
        {
            Interlocked.Increment(ref _inFlight);
            if (!_channel.Writer.TryWrite(job))
            {
                Interlocked.Decrement(ref _inFlight);
                return false;
            }
            return true;
        }

        public void Complete()
        {
            _channel.Writer.TryComplete();
        }

        private async Task ProcessLoopAsync()
        {
            await foreach (WebhookJob job in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    ExtensionCallbackDto result = await _owner.ExecuteAsync(job).ConfigureAwait(false);
                    _owner.DispatchCompletion(result);
                }
                catch (Exception ex)
                {
                    ExtensionLogger.Error("Unexpected worker exception while delivering webhook.", ex);
                }
                finally
                {
                    Interlocked.Decrement(ref _inFlight);
                }
            }
        }
    }
}
