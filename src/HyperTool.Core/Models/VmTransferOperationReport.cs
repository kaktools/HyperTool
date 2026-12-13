namespace HyperTool.Models;

public sealed class VmTransferOperationReport
{
    public string OperationId { get; set; } = string.Empty;

    public string OperationType { get; set; } = string.Empty;

    public string VmName { get; set; } = string.Empty;

    public string RequestedVmName { get; set; } = string.Empty;

    public string Mode { get; set; } = string.Empty;

    public string SourcePath { get; set; } = string.Empty;

    public string DestinationPath { get; set; } = string.Empty;

    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset CompletedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool Success { get; set; }

    public bool VerificationPassed { get; set; }

    public string VerificationSummary { get; set; } = string.Empty;

    public string FailureMessage { get; set; } = string.Empty;

    public bool? MatrixImportCompleted { get; set; }

    public bool? MatrixVmVisibleInHostList { get; set; }

    public bool? MatrixDestinationValidated { get; set; }

    public bool? MatrixNameConflictResolved { get; set; }

    public bool? MatrixSwitchFallbackResolved { get; set; }

    public bool? MatrixStagingCleanupSucceeded { get; set; }

    public bool RenamedDueToConflict { get; set; }

    public string SwitchFallbackMode { get; set; } = string.Empty;

    public int SwitchFallbackAdjustedAdapters { get; set; }

    public List<string> Warnings { get; set; } = [];
}
