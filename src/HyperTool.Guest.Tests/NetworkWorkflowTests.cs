using System.Diagnostics;
using System.Text;
using HyperTool.Models;
using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public class NetworkWorkflowTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData(" LOCALHOST ")]
    [InlineData("::1")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("localhost.")]
    public void LoopbackSettingsMigrateToRecommendedHost(string host)
    {
        var target = HyperVPowerShellService.ConsoleTarget(host);
        Assert.Equal(HyperVPowerShellService.RecommendedConsoleHost(), target);
        Assert.Equal(Environment.MachineName, target.Split('.')[0]);
        Assert.Equal(target, HyperVPowerShellService.ConsoleTarget(target));
    }

    [Fact]
    public void UpgradingFrom303SavesRecommendedHostAndKeepsExplicitOverrides()
    {
        var config = new ConfigService();
        var path = Path.GetTempFileName();
        try
        {
            var recommended = HyperVPowerShellService.RecommendedConsoleHost();
            Assert.Equal(recommended, HyperToolConfig.CreateDefault().VmConnectComputerName);
            File.WriteAllText(path, """{"vmConnectComputerName":"localhost"}""");
            Assert.Equal(recommended, config.LoadOrCreate(path).Config.VmConnectComputerName);
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(recommended, json.RootElement.GetProperty("vmConnectComputerName").GetString());
            File.WriteAllText(path, """{"vmConnectComputerName":"vmserver.example"}""");
            Assert.Equal("vmserver.example", config.LoadOrCreate(path).Config.VmConnectComputerName);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ExplicitConsoleNamesArePreserved()
    {
        Assert.Equal(Environment.MachineName, HyperVPowerShellService.ConsoleTarget(Environment.MachineName));
        Assert.Equal("vmserver.example", HyperVPowerShellService.ConsoleTarget(" vmserver.example "));
    }

    [Fact]
    public async Task TrayAndWindowShareOnlyPendingReads()
    {
        var reads = new GuestNetworkReads();
        var pending = new TaskCompletionSource<GuestVmNetworkOverviewResult>();
        var requests = 0;
        Task<GuestVmNetworkOverviewResult> Fetch() { requests++; return pending.Task; }
        var a = reads.ReadAsync(Fetch);
        var b = reads.ReadAsync(Fetch);
        pending.SetResult(new() { Success = false });
        await Task.WhenAll(a, b);
        Assert.Equal(1, requests);
        await reads.ReadAsync(Fetch);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task LateResponseBeforeSwitchIsDiscarded()
    {
        var reads = new GuestNetworkReads();
        var old = new TaskCompletionSource<GuestVmNetworkOverviewResult>();
        var current = new TaskCompletionSource<GuestVmNetworkOverviewResult>();
        var requests = 0;
        Task<GuestVmNetworkOverviewResult> Fetch() => ++requests == 1 ? old.Task : current.Task;
        var a = reads.ReadAsync(Fetch);
        reads.Invalidate();
        var b = reads.ReadAsync(Fetch);
        old.SetResult(new() { VmName = "old" });
        current.SetResult(new() { VmName = "new" });
        Assert.Equal("new", (await a).VmName);
        Assert.Same(await a, await b);
        Assert.Equal(2, requests);
    }

    [Theory]
    [InlineData(0, "Private", "Public")]
    [InlineData(42, "DomainAuthenticated", "Private")]
    [InlineData(42, "Public", "DomainAuthenticated")]
    public void InvalidProfileCannotRequestElevation(int index, string current, string requested)
    {
        Assert.Throws<InvalidOperationException>(() => HyperVPowerShellService.BuildNetworkProfileScript(
            new() { AdapterName = "NIC", InterfaceIndex = index, NetworkProfileName = "LAN", NetworkProfileCategory = current }, requested));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuestOverviewUsesOnlySocketVmAndSkipsWarmSwitchQuery(bool includeSwitches)
    {
        if (!OperatingSystem.IsWindows()) return;
        var id = Guid.NewGuid();
        var script = """
            Import-Module Microsoft.PowerShell.Utility
            function Get-VM($Id) { [pscustomobject]@{ Id=$Id; Name='test[1]' } }
            function Get-VMNetworkAdapter($VM) {
                if ($VM.Name -ne 'test[1]') {throw 'wrong VM'}
                [pscustomobject]@{ Name='NIC1'; SwitchName='Dock'; IPAddresses=@('10.0.0.1','') }
                [pscustomobject]@{ Name='NIC2'; IPAddresses=@() }
            }
            function Get-VMSwitch { [pscustomobject]@{ Name='Dock'; SwitchType='External' } }
            """ + "\n" + HyperVPowerShellService.GuestNetworkScript(id, includeSwitches);
        var run = await RunSimulationAsync(script);
        Assert.Equal(0, run.ExitCode);
        var result = System.Text.Json.JsonSerializer.Deserialize<GuestVmNetworkOverviewResult>(run.Output)!;
        Assert.Equal(id.ToString(), result.VmId);
        Assert.Equal(2, result.Adapters.Count);
        Assert.Equal("10.0.0.1", Assert.Single(result.Adapters[0].IpAddresses));
        Assert.Empty(result.Adapters[1].IpAddresses);
        Assert.Equal(includeSwitches ? 1 : 0, result.Switches.Count);
    }

    [Fact]
    public async Task FleetReadBatchesChildQueriesAndKeepsPerVmMappings()
    {
        if (!OperatingSystem.IsWindows()) return;
        var script = """
            Import-Module Microsoft.PowerShell.Utility
            function Get-VM {
                [pscustomobject]@{ Name='one'; State='Running' }
                [pscustomobject]@{ Name='two'; State='Off' }
            }
            function Get-VMNetworkAdapter($VM) {
                if ($VM.Count -ne 2) { throw 'not batched' }
                [pscustomobject]@{ VMName='one'; SwitchName='LAN' }
                [pscustomobject]@{ VMName='one'; SwitchName='secondary' }
            }
            function Get-VMDvdDrive($VM) {
                if ($VM.Count -ne 2) { throw 'not batched' }
                [pscustomobject]@{ VMName='two'; Path='disk.iso' }
            }
            """ + "\n" + HyperVPowerShellService.VmInventoryScript;
        var run = await RunSimulationAsync(script);
        Assert.Equal(0, run.ExitCode);
        using var lines = System.Text.Json.JsonDocument.Parse(run.Output);
        Assert.Equal("LAN", lines.RootElement[0].GetProperty("CurrentSwitchName").GetString());
        Assert.False(lines.RootElement[0].GetProperty("HasMountedIso").GetBoolean());
        Assert.Equal("", lines.RootElement[1].GetProperty("CurrentSwitchName").GetString());
        Assert.Equal("disk.iso", lines.RootElement[1].GetProperty("MountedIsoPath").GetString());
    }

    // Only stand-ins, with module autoloading disabled. No actual network changes or UAC prompts.
    private static async Task<(int ExitCode, string Output)> RunSimulationAsync(string script)
    {
        var ps = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        var command = "$PSModuleAutoLoadingPreference='None'; $ErrorActionPreference='Stop';\n" + script;
        ps.Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        using var process = Process.Start(ps)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        await errors;
        return (process.ExitCode, (await output).Trim());
    }

    [Theory]
    [InlineData("NIC2", "Dock", "connected-NIC2\r\nChanged")]
    [InlineData("NIC2", null, "disconnected-NIC2\r\nChanged")]
    [InlineData("NIC1", "Dock", "Unchanged")]
    [InlineData(null, "Dock", "")]
    [InlineData("NIC3", "Dock", "")]
    [InlineData("NIC2", "NoSuchSwitch", "")]
    public async Task SwitchChangesOneExactAdapterOrNone(string? adapter, string? target, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        var script = """
            function Get-VMNetworkAdapter {
                [pscustomobject]@{ VMName='demo'; Name='NIC1'; SwitchName='Dock' }
                [pscustomobject]@{ VMName='demo'; Name='NIC2'; SwitchName='Default' }
            }
            function Get-VMSwitch { [pscustomobject]@{ Name='Dock' } }
            function Connect-VMNetworkAdapter($VMNetworkAdapter,$VMSwitch) { 'connected-' + $VMNetworkAdapter.Name }
            function Disconnect-VMNetworkAdapter($VMNetworkAdapter) { 'disconnected-' + $VMNetworkAdapter.Name }
            """ + "\n" + HyperVPowerShellService.BuildSwitchScript("demo", adapter, target);
        var result = await RunSimulationAsync(script);
        Assert.Equal(expected, result.Output);
        Assert.Equal(expected.Length > 0, result.ExitCode == 0);
    }

    [Theory]
    [InlineData("Public", "LAN", true, 0, "changed")]
    [InlineData("Private", "LAN", true, 0, "")]
    [InlineData("DomainAuthenticated", "LAN", true, 6, "")]
    [InlineData("Public", "Other", true, 5, "")]
    [InlineData("Public", "LAN", false, 7, "changed")]
    public async Task OnlyVerifiedProfileReportsSuccess(string category, string network, bool effective, int exit, string output)
    {
        if (!OperatingSystem.IsWindows()) return;
        var mutation = HyperVPowerShellService.BuildNetworkProfileScript(
            new() { InterfaceIndex = 42, AdapterName = "NIC[1]", NetworkProfileName = "LAN", NetworkProfileCategory = "Public" }, "Private");
        var simulated = $$"""
            function Import-Module {}
            function Start-Sleep {}
            $row = [pscustomobject]@{ InterfaceIndex=42; InterfaceAlias='NIC[1]'; Name='{{network}}'; NetworkCategory='{{category}}' }
            function Get-NetConnectionProfile { $row; [pscustomobject]@{ InterfaceIndex=71; NetworkCategory='Private' } }
            function Set-NetConnectionProfile($InputObject,$NetworkCategory) {
                if ($InputObject.InterfaceIndex -ne 42) { throw 'Incorrect adapter' }
                if ('{{effective}}' -eq 'True') { $InputObject.NetworkCategory = $NetworkCategory }
                'changed'
            }
            """ + "\n" + mutation;
        var result = await RunSimulationAsync(simulated);
        Assert.Equal(output, result.Output);
        Assert.Equal(exit, result.ExitCode);
    }
}
