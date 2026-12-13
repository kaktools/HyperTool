using HyperTool.Models;
using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class VmTransferReportFormatterTests
{
    [Fact]
    public void BuildCloneFailureWarnings_WhenStagingCleanupFails_ContainsCleanupWarning()
    {
        var warnings = VmTransferReportFormatter.BuildCloneFailureWarnings(
            vmVisibleInHostList: true,
            destinationValidated: true,
            nameConflictResolved: true,
            stagingCleanupSucceeded: false);

        Assert.Contains(warnings, warning => warning.Contains("Staging", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildCloneFailureWarnings_WhenDestinationValidationFails_ContainsDestinationWarning()
    {
        var warnings = VmTransferReportFormatter.BuildCloneFailureWarnings(
            vmVisibleInHostList: true,
            destinationValidated: false,
            nameConflictResolved: true,
            stagingCleanupSucceeded: true);

        Assert.Contains(warnings, warning => warning.Contains("Zielpfad", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildCloneFailureWarnings_WhenNameConflictUnresolved_ContainsConflictWarning()
    {
        var warnings = VmTransferReportFormatter.BuildCloneFailureWarnings(
            vmVisibleInHostList: true,
            destinationValidated: true,
            nameConflictResolved: false,
            stagingCleanupSucceeded: true);

        Assert.Contains(warnings, warning => warning.Contains("Namenskonflikt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildRestorePartialFailureMatrix_WhenRestoreReportHasFailures_ShowsFailRows()
    {
        var report = new VmTransferOperationReport
        {
            OperationType = "import",
            Mode = "restore",
            OperationId = "restore-123",
            CompletedAtUtc = DateTimeOffset.UtcNow,
            MatrixImportCompleted = true,
            MatrixVmVisibleInHostList = false,
            MatrixDestinationValidated = null,
            MatrixNameConflictResolved = true,
            MatrixSwitchFallbackResolved = false,
            VerificationPassed = false
        };

        var matrix = VmTransferReportFormatter.BuildRestorePartialFailureMatrix(report);

        Assert.Contains("[FAIL] VM in Hostliste sichtbar", matrix, StringComparison.Ordinal);
        Assert.Contains("[FAIL] Netzwerk-Fallback ohne Restfehler", matrix, StringComparison.Ordinal);
        Assert.Contains("[N/A] Zielpfad verifiziert", matrix, StringComparison.Ordinal);
    }
}
