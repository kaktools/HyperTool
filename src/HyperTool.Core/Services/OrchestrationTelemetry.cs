using Serilog;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading;

namespace HyperTool.Services;

public static class OrchestrationTelemetry
{
    private static readonly ConcurrentDictionary<string, OperationCounters> CountersByOperation = new(StringComparer.OrdinalIgnoreCase);
    private static long _sequence;

    public static OperationScope Begin(string operation, string source, string? fingerprint = null)
    {
        var normalizedOperation = NormalizeOperation(operation);
        var normalizedSource = NormalizeSource(source);
        var normalizedFingerprint = NormalizeFingerprint(fingerprint);

        var counters = CountersByOperation.GetOrAdd(normalizedOperation, static _ => new OperationCounters());
        counters.OnStart();

        var eventId = BuildEventId();
        Log.Debug(
            "trace.op.begin Operation={Operation}; EventId={EventId}; Source={Source}; Fingerprint={Fingerprint}",
            normalizedOperation,
            eventId,
            normalizedSource,
            normalizedFingerprint);

        return new OperationScope(normalizedOperation, normalizedSource, normalizedFingerprint, eventId, counters);
    }

    public static async Task TrackAsync(
        string operation,
        string source,
        string? fingerprint,
        Func<OperationScope, Task> action)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        using var scope = Begin(operation, source, fingerprint);
        try
        {
            await action(scope);
            scope.MarkSuccess();
        }
        catch (Exception ex)
        {
            scope.MarkFailure("exception", ex);
            throw;
        }
    }

    public static async Task<T> TrackAsync<T>(
        string operation,
        string source,
        string? fingerprint,
        Func<OperationScope, Task<T>> action)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        using var scope = Begin(operation, source, fingerprint);
        try
        {
            var result = await action(scope);
            scope.MarkSuccess();
            return result;
        }
        catch (Exception ex)
        {
            scope.MarkFailure("exception", ex);
            throw;
        }
    }

    public static OrchestrationTelemetrySnapshot GetSnapshot()
    {
        var operations = CountersByOperation
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Value.ToSnapshot(entry.Key))
            .ToList();

        return new OrchestrationTelemetrySnapshot
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            Operations = new ReadOnlyCollection<OrchestrationOperationSnapshot>(operations),
            TotalStarted = operations.Sum(static item => item.Started),
            TotalSucceeded = operations.Sum(static item => item.Succeeded),
            TotalFailed = operations.Sum(static item => item.Failed),
            TotalActive = operations.Sum(static item => item.Active)
        };
    }

    public static bool TryGetOperationSnapshot(string operation, out OrchestrationOperationSnapshot snapshot)
    {
        snapshot = new OrchestrationOperationSnapshot { Operation = NormalizeOperation(operation) };
        var key = NormalizeOperation(operation);
        if (!CountersByOperation.TryGetValue(key, out var counters))
        {
            return false;
        }

        snapshot = counters.ToSnapshot(key);
        return true;
    }

    private static string BuildEventId()
    {
        var sequence = Interlocked.Increment(ref _sequence);
        return $"{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{sequence:x8}";
    }

    private static string NormalizeOperation(string operation)
    {
        return string.IsNullOrWhiteSpace(operation) ? "unknown" : operation.Trim();
    }

    private static string NormalizeSource(string source)
    {
        return string.IsNullOrWhiteSpace(source) ? "unknown" : source.Trim();
    }

    private static string NormalizeFingerprint(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return "none";
        }

        var value = fingerprint.Trim();
        if (value.Length <= 200)
        {
            return value;
        }

        return value[..200];
    }

    internal sealed class OperationCounters
    {
        private long _started;
        private long _succeeded;
        private long _failed;
        private long _active;
        private long _totalDurationMs;
        private long _maxDurationMs;
        private long _lastDurationMs;
        private long _lastCompletedAtUnixMs;

        public void OnStart()
        {
            Interlocked.Increment(ref _started);
            Interlocked.Increment(ref _active);
        }

        public void OnComplete(bool success, long durationMs)
        {
            Interlocked.Decrement(ref _active);
            Interlocked.Add(ref _totalDurationMs, Math.Max(0, durationMs));
            Interlocked.Exchange(ref _lastDurationMs, Math.Max(0, durationMs));
            Interlocked.Exchange(ref _lastCompletedAtUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

            if (success)
            {
                Interlocked.Increment(ref _succeeded);
            }
            else
            {
                Interlocked.Increment(ref _failed);
            }

            while (true)
            {
                var currentMax = Volatile.Read(ref _maxDurationMs);
                if (durationMs <= currentMax)
                {
                    break;
                }

                if (Interlocked.CompareExchange(ref _maxDurationMs, durationMs, currentMax) == currentMax)
                {
                    break;
                }
            }
        }

        public OrchestrationOperationSnapshot ToSnapshot(string operation)
        {
            var started = Interlocked.Read(ref _started);
            var succeeded = Interlocked.Read(ref _succeeded);
            var failed = Interlocked.Read(ref _failed);
            var totalDurationMs = Interlocked.Read(ref _totalDurationMs);
            var maxDurationMs = Interlocked.Read(ref _maxDurationMs);
            var lastDurationMs = Interlocked.Read(ref _lastDurationMs);
            var lastCompletedAtUnixMs = Interlocked.Read(ref _lastCompletedAtUnixMs);

            DateTimeOffset? lastCompletedAtUtc = null;
            if (lastCompletedAtUnixMs > 0)
            {
                lastCompletedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(lastCompletedAtUnixMs);
            }

            return new OrchestrationOperationSnapshot
            {
                Operation = operation,
                Started = started,
                Succeeded = succeeded,
                Failed = failed,
                Active = Math.Max(0, Interlocked.Read(ref _active)),
                TotalDurationMs = totalDurationMs,
                AverageDurationMs = started <= 0 ? 0 : Math.Round(totalDurationMs / (double)started, 2),
                MaxDurationMs = maxDurationMs,
                LastDurationMs = lastDurationMs,
                LastCompletedAtUtc = lastCompletedAtUtc
            };
        }
    }

    public sealed class OperationScope : IDisposable
    {
        private readonly string _operation;
        private readonly string _source;
        private readonly string _fingerprint;
        private readonly string _eventId;
        private readonly OperationCounters _counters;
        private readonly long _startedAtTicks;
        private int _completed;

        internal OperationScope(
            string operation,
            string source,
            string fingerprint,
            string eventId,
            OperationCounters counters)
        {
            _operation = operation;
            _source = source;
            _fingerprint = fingerprint;
            _eventId = eventId;
            _counters = counters;
            _startedAtTicks = Stopwatch.GetTimestamp();
        }

        public string EventId => _eventId;

        public void MarkSuccess(string detail = "ok")
        {
            Complete(success: true, detail: detail, exception: null);
        }

        public void MarkFailure(string detail, Exception? exception = null)
        {
            Complete(success: false, detail: string.IsNullOrWhiteSpace(detail) ? "failed" : detail.Trim(), exception);
        }

        public void Dispose()
        {
            MarkSuccess("implicit");
        }

        private void Complete(bool success, string detail, Exception? exception)
        {
            if (Interlocked.Exchange(ref _completed, 1) == 1)
            {
                return;
            }

            var elapsedTicks = Stopwatch.GetTimestamp() - _startedAtTicks;
            var durationMs = (long)Math.Round(elapsedTicks * 1000d / Stopwatch.Frequency);
            _counters.OnComplete(success, durationMs);

            if (success)
            {
                Log.Debug(
                    "trace.op.end Operation={Operation}; EventId={EventId}; Source={Source}; Fingerprint={Fingerprint}; Success={Success}; DurationMs={DurationMs}; Detail={Detail}",
                    _operation,
                    _eventId,
                    _source,
                    _fingerprint,
                    true,
                    durationMs,
                    detail);

                return;
            }

            if (exception is null)
            {
                Log.Warning(
                    "trace.op.end Operation={Operation}; EventId={EventId}; Source={Source}; Fingerprint={Fingerprint}; Success={Success}; DurationMs={DurationMs}; Detail={Detail}",
                    _operation,
                    _eventId,
                    _source,
                    _fingerprint,
                    false,
                    durationMs,
                    detail);
                return;
            }

            Log.Warning(
                exception,
                "trace.op.end Operation={Operation}; EventId={EventId}; Source={Source}; Fingerprint={Fingerprint}; Success={Success}; DurationMs={DurationMs}; Detail={Detail}",
                _operation,
                _eventId,
                _source,
                _fingerprint,
                false,
                durationMs,
                detail);
        }
    }
}

public sealed class OrchestrationTelemetrySnapshot
{
    public DateTimeOffset GeneratedAtUtc { get; init; }
    public long TotalStarted { get; init; }
    public long TotalSucceeded { get; init; }
    public long TotalFailed { get; init; }
    public long TotalActive { get; init; }
    public IReadOnlyList<OrchestrationOperationSnapshot> Operations { get; init; } = [];
}

public sealed class OrchestrationOperationSnapshot
{
    public string Operation { get; init; } = string.Empty;
    public long Started { get; init; }
    public long Succeeded { get; init; }
    public long Failed { get; init; }
    public long Active { get; init; }
    public long TotalDurationMs { get; init; }
    public double AverageDurationMs { get; init; }
    public long MaxDurationMs { get; init; }
    public long LastDurationMs { get; init; }
    public DateTimeOffset? LastCompletedAtUtc { get; init; }
}
