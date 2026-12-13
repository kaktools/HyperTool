using HyperTool.Models;
using HyperTool.Services;
using System.Text.Json;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class VmTransferOperationReportServiceTests
{
    [Fact]
    public async Task PersistAsync_WritesReportFile()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "HyperTool.Tests", "transfer-reports", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var service = new VmTransferOperationReportService(tempRoot);
            var report = new VmTransferOperationReport
            {
                OperationId = service.CreateOperationId("clone"),
                OperationType = "clone",
                VmName = "DevVm",
                RequestedVmName = "DevVm-clone",
                Mode = "copy",
                SourcePath = "DevVm",
                DestinationPath = @"D:\HyperV\Imports",
                StartedAtUtc = DateTimeOffset.UtcNow,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Success = true,
                VerificationPassed = true,
                VerificationSummary = "ok"
            };

            var reportPath = await service.PersistAsync(report);

            Assert.False(string.IsNullOrWhiteSpace(reportPath));
            Assert.True(File.Exists(reportPath));

            var json = await File.ReadAllTextAsync(reportPath!);
            using var document = JsonDocument.Parse(json);

            Assert.Equal("clone", document.RootElement.GetProperty("OperationType").GetString());
            Assert.Equal("DevVm", document.RootElement.GetProperty("VmName").GetString());
            Assert.True(document.RootElement.GetProperty("Success").GetBoolean());
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    [Fact]
    public void ContainsVmConfigArtifacts_ReturnsTrue_WhenVmcxExists()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "HyperTool.Tests", "transfer-artifacts", Guid.NewGuid().ToString("N"));
        var vmFolder = Path.Combine(tempRoot, "Virtual Machines");
        Directory.CreateDirectory(vmFolder);
        var vmConfigPath = Path.Combine(vmFolder, "test.vmcx");
        File.WriteAllText(vmConfigPath, "dummy");

        try
        {
            var containsArtifacts = VmTransferOperationReportService.ContainsVmConfigArtifacts(tempRoot);
            Assert.True(containsArtifacts);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch
            {
            }
        }
    }
}
