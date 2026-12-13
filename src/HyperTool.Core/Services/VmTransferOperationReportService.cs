using HyperTool.Models;
using Serilog;
using System.Text;
using System.Text.Json;

namespace HyperTool.Services;

public sealed class VmTransferOperationReportService
{
    private readonly string _reportDirectoryPath;

    public VmTransferOperationReportService(string? reportDirectoryPath = null)
    {
        _reportDirectoryPath = string.IsNullOrWhiteSpace(reportDirectoryPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HyperTool", "transfer-reports")
            : reportDirectoryPath.Trim();
    }

    public string CreateOperationId(string prefix)
    {
        var normalizedPrefix = string.IsNullOrWhiteSpace(prefix)
            ? "transfer"
            : SanitizeFileNamePart(prefix);
        return normalizedPrefix + "-" + Guid.NewGuid().ToString("N")[..10];
    }

    public async Task<string?> PersistAsync(VmTransferOperationReport report, CancellationToken cancellationToken = default)
    {
        try
        {
            Directory.CreateDirectory(_reportDirectoryPath);

            var startedAt = report.StartedAtUtc == DateTimeOffset.MinValue
                ? DateTimeOffset.UtcNow
                : report.StartedAtUtc;

            var fileName = string.Concat(
                startedAt.ToString("yyyyMMdd-HHmmss"),
                "-",
                SanitizeFileNamePart(report.OperationType),
                "-",
                SanitizeFileNamePart(report.OperationId),
                ".json");

            var filePath = Path.Combine(_reportDirectoryPath, fileName);
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            await File.WriteAllTextAsync(filePath, json, Encoding.UTF8, cancellationToken);
            return filePath;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Persisting VM transfer operation report failed. OperationType={OperationType}; OperationId={OperationId}", report.OperationType, report.OperationId);
            return null;
        }
    }

    public async Task<VmTransferOperationReport?> TryLoadLatestReportAsync(string operationType, string? mode = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(operationType) || !Directory.Exists(_reportDirectoryPath))
        {
            return null;
        }

        var normalizedOperationType = operationType.Trim();
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? null : mode.Trim();

        try
        {
            foreach (var filePath in Directory
                         .EnumerateFiles(_reportDirectoryPath, "*.json", SearchOption.TopDirectoryOnly)
                         .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();

                VmTransferOperationReport? candidate;
                try
                {
                    var json = await File.ReadAllTextAsync(filePath, cancellationToken);
                    candidate = JsonSerializer.Deserialize<VmTransferOperationReport>(json);
                }
                catch
                {
                    continue;
                }

                if (candidate is null)
                {
                    continue;
                }

                if (!string.Equals(candidate.OperationType, normalizedOperationType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (normalizedMode is not null
                    && !string.Equals(candidate.Mode, normalizedMode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return candidate;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Loading latest VM transfer report failed. OperationType={OperationType}; Mode={Mode}", normalizedOperationType, normalizedMode);
        }

        return null;
    }

    public static bool ContainsVmConfigArtifacts(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return false;
        }

        try
        {
            return Directory.EnumerateFiles(path, "*.vmcx", SearchOption.AllDirectories).Any()
                   || Directory.EnumerateFiles(path, "*.xml", SearchOption.AllDirectories).Any();
        }
        catch
        {
            return false;
        }
    }

    private static string SanitizeFileNamePart(string? value)
    {
        var text = string.IsNullOrWhiteSpace(value)
            ? "na"
            : value.Trim();

        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            text = text.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(text)
            ? "na"
            : text;
    }
}
