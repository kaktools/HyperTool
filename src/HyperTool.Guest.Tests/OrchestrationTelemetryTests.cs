using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class OrchestrationTelemetryTests
{
    [Fact]
    public void Begin_ThenDispose_RecordsSuccessfulCompletion()
    {
        var operation = "test.telemetry.success." + Guid.NewGuid().ToString("N");

        using (var scope = OrchestrationTelemetry.Begin(operation, "OrchestrationTelemetryTests.Begin_ThenDispose"))
        {
            Assert.False(string.IsNullOrWhiteSpace(scope.EventId));
        }

        Assert.True(OrchestrationTelemetry.TryGetOperationSnapshot(operation, out var snapshot));
        Assert.Equal(1, snapshot.Started);
        Assert.Equal(1, snapshot.Succeeded);
        Assert.Equal(0, snapshot.Failed);
        Assert.Equal(0, snapshot.Active);
        Assert.True(snapshot.LastDurationMs >= 0);
    }

    [Fact]
    public void MarkFailure_RecordsFailedCompletion()
    {
        var operation = "test.telemetry.failure." + Guid.NewGuid().ToString("N");

        using (var scope = OrchestrationTelemetry.Begin(operation, "OrchestrationTelemetryTests.MarkFailure"))
        {
            scope.MarkFailure("expected-failure");
        }

        Assert.True(OrchestrationTelemetry.TryGetOperationSnapshot(operation, out var snapshot));
        Assert.Equal(1, snapshot.Started);
        Assert.Equal(0, snapshot.Succeeded);
        Assert.Equal(1, snapshot.Failed);
        Assert.Equal(0, snapshot.Active);
    }

    [Fact]
    public async Task TrackAsync_OnException_RecordsFailureAndRethrows()
    {
        var operation = "test.telemetry.track.failure." + Guid.NewGuid().ToString("N");

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await OrchestrationTelemetry.TrackAsync(
                operation,
                "OrchestrationTelemetryTests.TrackAsync_OnException",
                "case:throw",
                async _ =>
                {
                    await Task.Yield();
                    throw new InvalidOperationException("boom");
                }));

        Assert.True(OrchestrationTelemetry.TryGetOperationSnapshot(operation, out var snapshot));
        Assert.Equal(1, snapshot.Started);
        Assert.Equal(0, snapshot.Succeeded);
        Assert.Equal(1, snapshot.Failed);
    }
}
