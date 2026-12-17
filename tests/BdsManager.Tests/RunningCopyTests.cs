namespace BdsManager.Tests;

public class RunningCopyTests
{
    [Fact]
    public void StartingAgainShowsTheRunningCopyEveryTime()
    {
        var name = @"Local\BDS-Manager-Test-" + Guid.NewGuid();
        Assert.False(RunningCopy.Show(name)); // nothing is listening

        using var shown = new SemaphoreSlim(0);
        using (RunningCopy.Listen(() => shown.Release(), name))
            for (var start = 0; start < 2; start++)
            {
                Assert.True(RunningCopy.Show(name));
                Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
            }
    }
}
