using BdsManager;

namespace BdsManager.Tests;

public sealed class BackupQueueTests
{
    [Fact]
    public async Task Only_as_many_as_the_limit_run_and_the_others_start_in_turn()
    {
        var queue = new BackupQueue(() => 1);
        var none = CancellationToken.None;
        var waited = 0;

        var a = queue.EnterAsync(first: false, none, () => waited++);
        var b = queue.EnterAsync(first: false, none, () => waited++);
        var c = queue.EnterAsync(first: false, none, () => waited++);

        Assert.True(a.IsCompletedSuccessfully);
        Assert.False(b.IsCompleted);
        Assert.Equal((1, 2, 2), (queue.Running, queue.Waiting, waited)); // the first did not have to wait

        queue.Leave();
        await b;
        Assert.False(c.IsCompleted);
        queue.Leave();
        await c;
        queue.Leave();
        Assert.Equal((0, 0), (queue.Running, queue.Waiting));
    }

    [Fact]
    public async Task One_that_was_asked_for_goes_before_the_scheduled_ones_but_after_others_asked_for()
    {
        var queue = new BackupQueue(() => 1);
        var none = CancellationToken.None;
        await queue.EnterAsync(first: false, none);
        var scheduled = queue.EnterAsync(first: false, none);
        var asked = queue.EnterAsync(first: true, none);
        var askedLater = queue.EnterAsync(first: true, none);

        queue.Leave();
        await asked;
        Assert.False(askedLater.IsCompleted);
        Assert.False(scheduled.IsCompleted);
        queue.Leave();
        await askedLater;
        Assert.False(scheduled.IsCompleted);
        queue.Leave();
        await scheduled;
    }

    [Fact]
    public async Task A_higher_limit_lets_waiting_ones_start_and_never_more_than_three()
    {
        var limit = 1;
        var queue = new BackupQueue(() => limit);
        var none = CancellationToken.None;
        var all = Enumerable.Range(0, 5).Select(_ => queue.EnterAsync(first: false, none)).ToList();
        Assert.Equal(1, all.Count(t => t.IsCompleted));

        limit = 2;
        queue.Recheck();
        await all[1];
        Assert.Equal((2, 3), (queue.Running, queue.Waiting));

        limit = 99; // not more than the most there is to choose
        queue.Recheck();
        await all[2];
        Assert.Equal((BackupQueue.Most, 2), (queue.Running, queue.Waiting));

        limit = 1; // lowered: those that run go on, no other starts until fewer than one run
        queue.Leave();
        queue.Leave();
        Assert.Equal((1, 2), (queue.Running, queue.Waiting));
        queue.Leave();
        await all[3];
    }

    [Fact]
    public async Task Cancelling_one_that_waits_takes_it_out_of_the_line()
    {
        var queue = new BackupQueue(() => 1);
        await queue.EnterAsync(first: false, CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        var waiting = queue.EnterAsync(first: false, cancel.Token);
        var behind = queue.EnterAsync(first: false, CancellationToken.None);

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal((1, 1), (queue.Running, queue.Waiting)); // it had not entered, so it has nothing to leave

        queue.Leave();
        await behind;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queue.EnterAsync(first: false, cancel.Token)); // cancelled before it came
        Assert.Equal((1, 0), (queue.Running, queue.Waiting));
    }
}
