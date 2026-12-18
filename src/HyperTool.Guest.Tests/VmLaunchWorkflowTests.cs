using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class VmLaunchWorkflowTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartsOnceAndRespectsConsolePreference(bool autoOpen)
    {
        var events = new List<string>();
        await VmLaunchWorkflow.RunAsync(
            _ => { events.Add("start"); return Task.CompletedTask; },
            autoOpen ? _ => { events.Add("open"); return Task.CompletedTask; } : null,
            ok => events.Add(ok ? "started" : "timeout"), CancellationToken.None);
        Assert.Equal(autoOpen ? "start,started,open" : "start,started", string.Join(",", events));
    }

    [Fact]
    public async Task StalledStartDoesNotBlockConsoleOrRepeatCommand()
    {
        var events = new List<string>();
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await VmLaunchWorkflow.RunAsync(
            _ => { events.Add("start"); return stalled.Task; },
            token => { token.ThrowIfCancellationRequested(); events.Add("open"); return Task.CompletedTask; },
            ok => events.Add(ok ? "started" : "timeout"), CancellationToken.None, TimeSpan.FromMilliseconds(50))
            .WaitAsync(TimeSpan.FromSeconds(3));
        stalled.SetResult();
        Assert.Equal("start,timeout,open", string.Join(",", events));
    }

    [Fact]
    public async Task FailureDoesNotOpenConsole()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => VmLaunchWorkflow.RunAsync(
            _ => Task.FromException(new InvalidOperationException()),
            _ => throw new Exception("unexpected console"), _ => throw new Exception("unexpected success"), CancellationToken.None));
    }

    [Fact]
    public async Task ShutdownCancelsPendingLaunchWithoutOpening()
    {
        using var lifetime = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VmLaunchWorkflow.RunAsync(
            token => { lifetime.Cancel(); return Task.Delay(Timeout.Infinite, token); },
            _ => throw new Exception("unexpected console"), _ => throw new Exception("unexpected success"), lifetime.Token));
    }
}
