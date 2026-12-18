using HyperTool.Models;

namespace HyperTool.Services;

// One host read for concurrent page and tray requests. A switch invalidates even
// unfinished reads, so a late reply cannot undo the new adapter selection.
public sealed class GuestNetworkReads
{
    private readonly object _sync = new();
    private Task<GuestVmNetworkOverviewResult>? _current;
    private long _generation;

    public void Invalidate()
    {
        lock (_sync)
        {
            _current = null;
            _generation++;
        }
    }

    public async Task<GuestVmNetworkOverviewResult> ReadAsync(Func<Task<GuestVmNetworkOverviewResult>> fetch)
    {
        while (true)
        {
            Task<GuestVmNetworkOverviewResult> pending;
            long generation;
            lock (_sync)
            {
                generation = _generation;
                pending = _current ??= fetch();
            }

            try
            {
                var result = await pending;
                lock (_sync)
                {
                    if (generation == _generation) return result;
                }
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_current, pending)) _current = null;
                }
            }
        }
    }
}
