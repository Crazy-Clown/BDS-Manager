using System.Net;
using System.Text;

namespace BdsManager;

public enum DiscordAnswer
{
    Sent,

    /// <summary>The webhook was deleted on Discord, or its address is wrong.</summary>
    Gone,

    /// <summary>Discord didn't take this message.</summary>
    Refused,

    /// <summary>Too many messages: try again after a while.</summary>
    Wait,

    /// <summary>Discord can't be reached, or has a problem of its own.</summary>
    Unreachable,
}

/// <param name="Detail">What went wrong, without the address.</param>
public sealed record DiscordResult(DiscordAnswer Answer, string Detail = "", TimeSpan RetryAfter = default);

/// <summary>
/// Posts messages on Discord in the background, one after another, so the server and the window never wait for it.
/// Messages that are waiting for the same channel go out together. Problems are reported without the address.
/// </summary>
public sealed class DiscordSender : IDisposable
{
    public const int MostWaiting = 100;
    private const int MostTogether = 1800; // characters
    private const int MostWaits = 5;       // for "too many messages"
    private static readonly TimeSpan[] Retries = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly HttpClient _http;
    private readonly Action<string> _log;
    private readonly Func<TimeSpan, Task> _wait;
    private readonly LinkedList<(string Address, string Text, DiscordMark? About)> _waiting = [];
    private readonly HashSet<string> _gone = [];
    private bool _working;
    private Task _work = Task.CompletedTask;

    /// <param name="log">Called on a background thread.</param>
    public DiscordSender(Action<string> log, HttpMessageHandler? handler = null, Func<TimeSpan, Task>? wait = null)
    {
        _log = log;
        _wait = wait ?? Task.Delay;
        // Never follows Discord somewhere else: the address is only for Discord.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("BDS-Manager");
    }

    /// <summary>Sends a message in the background.</summary>
    public void Post(string address, string text, DiscordMark? about = null)
    {
        lock (_waiting)
        {
            if (_gone.Contains(address)) return;
            if (_waiting.Count >= MostWaiting) _waiting.RemoveFirst(); // Discord has been out of reach for long: the newest matter most
            _waiting.AddLast((address, text, about));
            if (_working) return;
            _working = true;
            _work = Task.Run(WorkAsync);
        }
    }

    /// <summary>Discord said that it doesn't know this webhook (any more).</summary>
    public bool IsGone(string address) { lock (_waiting) return _gone.Contains(address); }

    /// <summary>Sends a message now, once, and says how it went.</summary>
    public async Task<DiscordResult> TestAsync(string address, string text, DiscordMark? about = null)
    {
        var result = await SendAsync(address, text, about).ConfigureAwait(false);
        if (result.Answer == DiscordAnswer.Sent)
            lock (_waiting) _gone.Remove(address);
        return result;
    }

    /// <summary>Waits until everything is sent, but no longer than <paramref name="most"/>. True if nothing is left.</summary>
    public bool Finish(TimeSpan most)
    {
        Task work;
        lock (_waiting) work = _work;
        return Task.WaitAny([work], most) == 0; // never throws, unlike Wait: BDS Manager is closing
    }

    private async Task WorkAsync()
    {
        while (Next() is { } next)
        {
            var result = await DeliverAsync(next.Address, next.Text, next.About).ConfigureAwait(false);
            if (result.Answer == DiscordAnswer.Sent) continue;
            if (result.Answer == DiscordAnswer.Gone)
            {
                lock (_waiting)
                {
                    _gone.Add(next.Address);
                    for (var node = _waiting.First; node != null;)
                    {
                        var following = node.Next;
                        if (node.Value.Address == next.Address) _waiting.Remove(node);
                        node = following;
                    }
                }
                _log("Discord no longer knows the webhook, so nothing more is posted there. Set it up again on the Server page.");
            }
            else _log($"A message could not be posted on Discord: {result.Detail}");
        }
    }

    /// <summary>The first message, with those after it for the same channel and about the same instance.</summary>
    private (string Address, string Text, DiscordMark? About)? Next()
    {
        lock (_waiting)
        {
            if (_waiting.First is not { } first)
            {
                _working = false;
                return null;
            }
            _waiting.RemoveFirst();
            var (address, text, about) = first.Value;
            while (_waiting.First is { } more && more.Value.Address == address && more.Value.About == about && text.Length + more.Value.Text.Length < MostTogether)
            {
                text += "\n" + more.Value.Text;
                _waiting.RemoveFirst();
            }
            return (address, text, about);
        }
    }

    private async Task<DiscordResult> DeliverAsync(string address, string text, DiscordMark? about)
    {
        var (waits, retries) = (0, 0);
        while (true)
        {
            var result = await SendAsync(address, text, about).ConfigureAwait(false);
            if (result.Answer == DiscordAnswer.Wait && waits++ < MostWaits) await _wait(result.RetryAfter).ConfigureAwait(false);
            else if (result.Answer == DiscordAnswer.Unreachable && retries < Retries.Length) await _wait(Retries[retries++]).ConfigureAwait(false);
            else return result;
        }
    }

    private async Task<DiscordResult> SendAsync(string address, string text, DiscordMark? about)
    {
        try
        {
            using var content = new StringContent(DiscordWebhook.Payload(text, about), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(address, content).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return new(DiscordAnswer.Sent);
            var status = (int)response.StatusCode;
            var detail = $"Discord answered with error {status}.";
            return response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => new(DiscordAnswer.Wait, detail, DiscordWebhook.RetryAfter(
                    response.Headers.TryGetValues("Retry-After", out var header) ? header.FirstOrDefault() : null,
                    await response.Content.ReadAsStringAsync().ConfigureAwait(false))),
                HttpStatusCode.Unauthorized or HttpStatusCode.NotFound => new(DiscordAnswer.Gone, detail),
                >= HttpStatusCode.InternalServerError => new(DiscordAnswer.Unreachable, detail),
                _ => new(DiscordAnswer.Refused, detail),
            };
        }
        catch (HttpRequestException ex) { return new(DiscordAnswer.Unreachable, ex.Message); }
        catch (IOException ex) { return new(DiscordAnswer.Unreachable, ex.Message); }
        catch (OperationCanceledException) { return new(DiscordAnswer.Unreachable, "Discord didn't answer in time."); }
        catch (ObjectDisposedException) { return new(DiscordAnswer.Refused, "BDS Manager is closing."); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or UriFormatException)
        {
            return new(DiscordAnswer.Refused, "The address of the webhook isn't valid."); // not the message: it can have the address in it
        }
    }

    public void Dispose() => _http.Dispose();
}
