namespace HyperTool.Services;

internal static class UsbStreamRelay
{
    internal static async Task RunAsync(Stream client, Stream server, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var outbound = client.CopyToAsync(server, lifetime.Token);
        var inbound = server.CopyToAsync(client, lifetime.Token);
        var first = await Task.WhenAny(outbound, inbound).ConfigureAwait(false);
        // Allow a final response to drain on EOF. A fault ends the session immediately.
        if (first.IsCompletedSuccessfully)
            lifetime.CancelAfter(TimeSpan.FromMilliseconds(350));
        else
            lifetime.Cancel();

        try
        {
            await Task.WhenAll(outbound, inbound).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && lifetime.IsCancellationRequested)
        {
            // Expected cancellation of the remaining read after a half-close.
        }
    }
}
