using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class GuestUsbReleaseTests
{
    private static string Port(int number, string bus, string server = "127.0.0.1:3240") =>
        $"Port {number:00}: device in use at high speed\r\n   -> usbip://{server}/{bus}\r\n";

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void WindowsAlwaysReleasesWhileNormalExitRespectsPreference(bool windows, bool preference, bool expected) =>
        Assert.Equal(expected, GuestUsbRelease.ShouldRelease(windows, preference));

    [Fact]
    public void ScopeUsesLiveProxyOrKnownLocalImportsAndRejectsOtherServers()
    {
        var table = Port(1, "1-7") + Port(2, "1-8.3", "localhost:3240")
            + Port(3, "1-7", "192.0.2.1:3240") + Port(4, "1-7", "127.0.0.1:4000")
            + "Port 05: busid 2-1\nPort 06: busid 1-7\n   -> usbip://other:3240/1-7\n";
        var known = new HashSet<string> { "1-7", "2-1" };
        Assert.Equal(new[] { 1, 2, 5 }, GuestUsbRelease.ParsePorts(table, known, true).Keys);
        Assert.Equal(new[] { 1, 5 }, GuestUsbRelease.ParsePorts(table, known, false).Keys);
    }

    [Fact]
    public async Task MultipleImportsAreDetachedBeforeReadbackWithoutAnyCachedBusIds()
    {
        var events = new List<string>();
        var result = await GuestUsbRelease.RunAsync(new HashSet<string>(), true, _ =>
        {
            events.Add("scan");
            return Task.FromResult(events.Count == 1 ? Port(7, "1-7.5") + Port(4, "1-8") : "");
        }, (port, _) => { events.Add($"detach {port}"); return Task.CompletedTask; },
            ex => throw ex, CancellationToken.None);
        Assert.Equal(new[] { "scan", "detach 7", "detach 4", "scan" }, events);
        Assert.Equal(new[] { "1-7.5", "1-8" }, result.Released);
        Assert.True(result.Verified);
        Assert.Empty(result.Remaining);
    }

    [Fact]
    public async Task StaleMappingIsNeverReusedAfterFailedDetach()
    {
        var samples = new Queue<string>([Port(2, "1-8"), Port(2, "1-8", "other:3240") + Port(9, "1-8"), ""]);
        var attempts = new List<int>();
        var result = await GuestUsbRelease.RunAsync(new HashSet<string>(), true,
            _ => Task.FromResult(samples.Dequeue()), (port, _) =>
            {
                attempts.Add(port);
                if (port == 2) throw new IOException("gone");
                return Task.CompletedTask;
            }, _ => { }, CancellationToken.None);
        Assert.Equal(new[] { 2, 9 }, attempts);
        Assert.Equal("1-8", Assert.Single(result.Released));
    }

    [Fact]
    public async Task SuccessfulCommandDoesNotCountAsConfirmedIfPortStillPresent()
    {
        var result = await GuestUsbRelease.RunAsync(new HashSet<string>(), true,
            _ => Task.FromResult(Port(3, "1-8")), (_, _) => Task.CompletedTask, _ => { }, CancellationToken.None);
        Assert.Empty(result.Released);
        Assert.Equal("1-8", Assert.Single(result.Remaining));
    }

    [Fact]
    public async Task FailedVerificationNeverReportsRelease()
    {
        var reads = 0;
        var result = await GuestUsbRelease.RunAsync(new HashSet<string>(), true,
            _ => ++reads == 1 ? Task.FromResult(Port(3, "1-8")) : throw new IOException(),
            (_, _) => Task.CompletedTask, _ => { }, CancellationToken.None);
        Assert.False(result.Verified);
        Assert.Empty(result.Released);
    }

    [Fact]
    public async Task StalledCommandCannotHoldWindowsShutdown()
    {
        using var deadline = new CancellationTokenSource(100);
        var stalled = new TaskCompletionSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GuestUsbRelease.RunAsync(
            new HashSet<string>(), true, _ => Task.FromResult(Port(4, "1-7")),
            (_, _) => stalled.Task, _ => { }, deadline.Token).WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void CancelledProcessStartNeverInvokesACommand()
    {
        Assert.Throws<OperationCanceledException>(() => WindowsSessionEnd.CheckCommandStart(new CancellationToken(true)));
    }
}
