namespace HyperTool.Services;

internal static class VmLaunchWorkflow
{
    // Start-VM runs synchronously. A successful return is sufficient to launch VMConnect.
    // On timeout the VM may already be starting. Never issue a second Start-VM.
    internal static async Task RunAsync(Func<CancellationToken, Task> start,
        Func<CancellationToken, Task>? openConsole, Action<bool> reportStart,
        CancellationToken token, TimeSpan? timeout = null)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));
        var confirmed = false;
        try
        {
            await start(deadline.Token).WaitAsync(deadline.Token);
            confirmed = true;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
        {
            // The PowerShell client is cancelled, not the VM.
        }

        token.ThrowIfCancellationRequested();
        reportStart(confirmed);
        if (openConsole is not null)
        {
            token.ThrowIfCancellationRequested();
            await openConsole(token).WaitAsync(TimeSpan.FromSeconds(10), token);
        }
    }
}
