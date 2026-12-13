using HyperTool.Models;
using System.Text.Json;

namespace HyperTool.Services;

public sealed class HyperVSocketFileGuestClient
{
    private static readonly PersistentHyperVConnection SharedDefaultConnection = new(
        HyperVSocketUsbTunnelDefaults.FileServiceId,
        "control-file-service");

    private readonly PersistentHyperVConnection _connection;
    private readonly object _sync = new();
    private readonly Dictionary<(string Op, string Share, string Path), Task<HostFileServiceResponse>> _pending = new();

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public HyperVSocketFileGuestClient(Guid? serviceId = null)
    {
        _connection = serviceId.HasValue
            ? new PersistentHyperVConnection(serviceId.Value, "control-file-service")
            : SharedDefaultConnection;
    }

    public Task<HostFileServiceResponse> PingAsync(CancellationToken cancellationToken)
    {
        return SendAsync(new HostFileServiceRequest
        {
            Operation = "ping"
        }, cancellationToken);
    }

    public Task<HostFileServiceResponse> ListSharesAsync(CancellationToken cancellationToken)
    {
        return SendAsync(new HostFileServiceRequest
        {
            Operation = "list-shares"
        }, cancellationToken);
    }

    public Task<HostFileServiceResponse> SendAsync(HostFileServiceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.RequestId))
        {
            request.RequestId = Guid.NewGuid().ToString("N");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var operation = request.Operation.Trim().ToLowerInvariant();
        if (operation is not ("metadata" or "list-directory" or "list-shares" or "ping"))
        {
            // A read following a mutation must not join an older metadata request.
            if (!CanReplay(operation))
            {
                lock (_sync) _pending.Clear();
            }
            return SendCoreAsync(request, cancellationToken);
        }

        var key = (operation, request.ShareId, request.RelativePath);
        lock (_sync)
        {
            if (_pending.TryGetValue(key, out var existing) && !existing.IsCompleted)
            {
                HyperVSocketConnectionMetrics.OnRequestCoalesced();
                return existing.WaitAsync(cancellationToken);
            }

            // Only the transport timeout governs a shared operation. Each waiter can cancel independently.
            var task = SendCoreAsync(request, CancellationToken.None);
            _pending[key] = task;
            _ = task.ContinueWith(completed =>
            {
                _ = completed.Exception;
                lock (_sync)
                {
                    if (_pending.TryGetValue(key, out var current) && ReferenceEquals(completed, current))
                        _pending.Remove(key);
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task.WaitAsync(cancellationToken);
        }
    }

    internal static bool CanReplay(string operation) =>
        operation is "metadata" or "list-directory" or "list-shares" or "ping" or "read-file";

    private async Task<HostFileServiceResponse> SendCoreAsync(HostFileServiceRequest request, CancellationToken cancellationToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linkedCts.CancelAfter(TimeSpan.FromMilliseconds(8000));

        var payload = JsonSerializer.Serialize(request, SerializerOptions);
        var responsePayload = await _connection.SendAndReceiveLineAsync(payload, linkedCts.Token, allowReplay: CanReplay(request.Operation));

        if (string.IsNullOrWhiteSpace(responsePayload))
        {
            throw new InvalidOperationException("Leere Antwort vom HyperTool File-Dienst.");
        }

        var response = JsonSerializer.Deserialize<HostFileServiceResponse>(responsePayload, SerializerOptions)
            ?? new HostFileServiceResponse();

        response.RequestId = string.IsNullOrWhiteSpace(response.RequestId)
            ? request.RequestId
            : response.RequestId;

        return response;
    }
}
