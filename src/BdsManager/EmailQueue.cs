namespace BdsManager;

/// <summary>Sends emails one after another, off the window's thread, in the order they were added.</summary>
public sealed class EmailQueue(AppLog log, Func<string, SmtpSettings, IReadOnlyList<string>, string, string, Task>? send = null)
{
    /// <summary>More than this don't wait, such as when the mail server can't be reached for a while.</summary>
    public const int Most = 50;

    private readonly Func<string, SmtpSettings, IReadOnlyList<string>, string, string, Task> _send =
        send ?? ((what, smtp, to, subject, body) => EmailSender.SendAsync(what, smtp, to, subject, body, log));
    private readonly object _lock = new();
    private Task _last = Task.CompletedTask;
    private int _waiting;

    /// <param name="what">The email, for the log.</param>
    /// <param name="done">Called afterwards, on another thread, with whether it was sent.</param>
    public void Add(string what, SmtpSettings smtp, IReadOnlyList<string> to, string subject, string body, Action<bool>? done = null)
    {
        lock (_lock)
        {
            if (_waiting >= Most)
            {
                log.Warning($"SMTP: {what} was left out: {Most} emails are waiting to be sent already");
                done?.Invoke(false);
                return;
            }
            _waiting++;
            var before = _last;
            _last = Task.Run(async () =>
            {
                await before;
                var sent = false;
                try
                {
                    await _send(what, smtp, to, subject, body);
                    sent = true;
                }
                catch (Exception) { } // it is in the log, and the next one must still go
                finally { lock (_lock) _waiting--; }
                done?.Invoke(sent);
            });
        }
    }

    /// <summary>Waits until all are sent, for so long at most.</summary>
    public void Finish(TimeSpan limit)
    {
        Task last;
        lock (_lock) last = _last;
        Task.WaitAny([last], limit); // never throws, unlike Wait: BDS Manager is closing
    }
}
