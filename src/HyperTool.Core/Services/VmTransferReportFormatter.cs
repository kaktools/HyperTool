using HyperTool.Models;

namespace HyperTool.Services;

public static class VmTransferReportFormatter
{
    public static string BuildRestorePartialFailureMatrix(VmTransferOperationReport? report)
    {
        if (report is null)
        {
            return "Restore-Teilfehler-Matrix: Kein Report gefunden.";
        }

        if (!string.Equals(report.OperationType, "import", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(report.Mode, "restore", StringComparison.OrdinalIgnoreCase))
        {
            return "Restore-Teilfehler-Matrix: Letzter Import-Report ist kein Restore-Lauf.";
        }

        var lines = new List<string>
        {
            "Restore-Teilfehler-Matrix (aus JSON-Report)",
            $"Operation-ID: {report.OperationId}",
            $"Abschluss: {report.CompletedAtUtc:yyyy-MM-dd HH:mm:ss} UTC",
            BuildMatrixLine("Import abgeschlossen", report.MatrixImportCompleted ?? report.Success),
            BuildMatrixLine("VM in Hostliste sichtbar", report.MatrixVmVisibleInHostList),
            BuildMatrixLine("Zielpfad verifiziert", report.MatrixDestinationValidated),
            BuildMatrixLine("Namenskonflikt sauber aufgelöst", report.MatrixNameConflictResolved),
            BuildMatrixLine("Netzwerk-Fallback ohne Restfehler", report.MatrixSwitchFallbackResolved),
            BuildMatrixLine("Gesamtverifikation", report.VerificationPassed)
        };

        if (report.Warnings.Count > 0)
        {
            lines.Add("Warnungen:");
            foreach (var warning in report.Warnings)
            {
                lines.Add("- " + warning);
            }
        }

        if (!string.IsNullOrWhiteSpace(report.FailureMessage))
        {
            lines.Add("Fehler: " + report.FailureMessage.Trim());
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static IReadOnlyList<string> BuildCloneFailureWarnings(
        bool vmVisibleInHostList,
        bool destinationValidated,
        bool nameConflictResolved,
        bool stagingCleanupSucceeded)
    {
        var warnings = new List<string>();

        if (!vmVisibleInHostList)
        {
            warnings.Add("Clone-VM ist nach Import noch nicht in der Host-VM-Liste sichtbar.");
        }

        if (!destinationValidated)
        {
            warnings.Add("Clone-Zielpfad konnte nach dem Import nicht verifiziert werden.");
        }

        if (!nameConflictResolved)
        {
            warnings.Add("Namenskonflikt wurde nicht eindeutig aufgelöst.");
        }

        if (!stagingCleanupSucceeded)
        {
            warnings.Add("Clone-Staging konnte nach Abschluss nicht vollständig bereinigt werden.");
        }

        return warnings;
    }

    private static string BuildMatrixLine(string label, bool? value)
    {
        if (!value.HasValue)
        {
            return "[N/A] " + label;
        }

        return value.Value
            ? "[OK] " + label
            : "[FAIL] " + label;
    }
}
