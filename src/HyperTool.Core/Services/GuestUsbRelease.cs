using System.Text.RegularExpressions;

namespace HyperTool.Services;

public sealed record GuestUsbReleaseResult(string[] Released, string[] Remaining, bool Verified);

public static class GuestUsbRelease
{
    private static readonly Regex Header = new(@"^\s*Port\s+(\d+):", RegexOptions.IgnoreCase);
    private static readonly Regex Endpoint = new(@"usbip://(?<host>[^\s/]+):(?<port>\d+)/(?<bus>\d+-\d+(?:\.\d+)*)(?=\s|$)", RegexOptions.IgnoreCase);
    private static readonly Regex Legacy = new(@"\bbusid\s+(\d+-\d+(?:\.\d+)*)\b", RegexOptions.IgnoreCase);

    public static bool ShouldRunDetachCommands(bool windowsEnding, bool disconnectOnExit) => !windowsEnding && disconnectOnExit;

    // "usbip port" is the client's live import table. usbipd state describes the server instead.
    internal static Dictionary<int, string> ParsePorts(string output, IReadOnlySet<string> ownedBusIds, bool proxyRunning)
    {
        var ports = new Dictionary<int, string>();
        int port = -1;
        string? bus = null;
        bool hasEndpoint = false;
        void Finish()
        {
            if (port >= 0 && bus is not null && (ownedBusIds.Contains(bus) || (hasEndpoint && proxyRunning)))
                ports[port] = bus;
        }

        foreach (var line in output.Split('\n'))
        {
            var header = Header.Match(line);
            if (header.Success)
            {
                Finish();
                port = int.TryParse(header.Groups[1].Value, out var value) ? value : -1;
                bus = null;
                hasEndpoint = false;
            }
            if (port < 0) continue;
            if (line.Contains("usbip://", StringComparison.OrdinalIgnoreCase))
            {
                hasEndpoint = true;
                var match = Endpoint.Match(line);
                var host = match.Groups["host"].Value;
                var local = host.Equals(HyperVSocketUsbTunnelDefaults.LoopbackAddress, StringComparison.OrdinalIgnoreCase)
                    || host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
                bus = match.Success && local && int.TryParse(match.Groups["port"].Value, out var service)
                    && service == HyperVSocketUsbTunnelDefaults.UsbIpTcpPort ? match.Groups["bus"].Value : null;
            }
            else if (!hasEndpoint && Legacy.Match(line) is { Success: true } legacy)
                bus = legacy.Groups[1].Value;
        }
        Finish();
        return ports;
    }

    public static async Task<GuestUsbReleaseResult> RunAsync(
        IReadOnlySet<string> ownedBusIds, bool proxyRunning,
        Func<CancellationToken, Task<string>> readPorts,
        Func<int, CancellationToken, Task> detachPort,
        Action<Exception> reportError, CancellationToken token)
    {
        var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var verified = false;
        for (var pass = 0; pass <= 3; pass++)
        {
            token.ThrowIfCancellationRequested();
            Dictionary<int, string> ports;
            try
            {
                using var scan = CancellationTokenSource.CreateLinkedTokenSource(token);
                scan.CancelAfter(TimeSpan.FromMilliseconds(1100));
                ports = ParsePorts(await readPorts(scan.Token).WaitAsync(scan.Token), ownedBusIds, proxyRunning);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                reportError(ex);
                if (pass == 3) break;
                await Task.Delay(100, token);
                continue;
            }

            remaining = ports.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
            requested.UnionWith(remaining);
            verified = true;
            if (ports.Count == 0 || pass == 3) break;
            verified = false;
            // Do not wait for a host acknowledgement between local detaches.
            // Re-read port assignments on every retry, since a port may have been reused.
            foreach (var port in ports.Keys)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                    attempt.CancelAfter(TimeSpan.FromMilliseconds(850));
                    await detachPort(port, attempt.Token).WaitAsync(attempt.Token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested) { reportError(ex); }
            }
            await Task.Delay(100 * (pass + 1), token);
        }

        return new GuestUsbReleaseResult(requested.Except(remaining).ToArray(), remaining.ToArray(), verified);
    }
}
