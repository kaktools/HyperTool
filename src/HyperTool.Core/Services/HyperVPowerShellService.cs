using HyperTool.Models;
using Serilog;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace HyperTool.Services;

public sealed class HyperVPowerShellService : IHyperVService
{
    // Batch the Hyper-V child queries once per inventory, rather than twice per VM.
    internal const string VmInventoryScript = """
            $machines = @(Get-VM)
            if (!$machines.Count) { return }
            $adapters = @{}
            $drives = @{}
            Get-VMNetworkAdapter -VM $machines -ErrorAction SilentlyContinue | ForEach-Object {
                $name = [string]$_.VMName
                if (!$adapters.ContainsKey($name)) { $adapters[$name] = $_ }
            }
            Get-VMDvdDrive -VM $machines -ErrorAction SilentlyContinue | ForEach-Object {
                $name = [string]$_.VMName
                if (!$drives.ContainsKey($name)) { $drives[$name] = $_ }
            }
            @(
                $machines | ForEach-Object {
                    $adapter = $adapters[$_.Name]
                    $dvd = $drives[$_.Name]
                    $dvdPath = if ($null -ne $dvd -and -not [string]::IsNullOrWhiteSpace($dvd.Path)) { $dvd.Path } else { '' }

                    [pscustomobject]@{
                        Name = $_.Name
                        VmId = if ($null -ne $_.VMId) { $_.VMId.Guid } else { '' }
                        State = $_.State.ToString()
                        Status = $_.Status
                        CurrentSwitchName = if ($null -ne $adapter -and $null -ne $adapter.SwitchName) { $adapter.SwitchName } else { '' }
                        HasMountedIso = -not [string]::IsNullOrWhiteSpace($dvdPath)
                        MountedIsoPath = $dvdPath
                    }
                }
            ) | ConvertTo-Json -Depth 4 -Compress
            """;

    public async Task<IReadOnlyList<HyperVVmInfo>> GetVmsAsync(CancellationToken cancellationToken)
    {
        const string fallbackScript = """
            @(
                Get-VM -ErrorAction SilentlyContinue | ForEach-Object {
                    [pscustomobject]@{
                        Name = $_.Name
                        VmId = if ($null -ne $_.VMId) { $_.VMId.Guid } else { '' }
                        State = $_.State.ToString()
                        Status = $_.Status
                        CurrentSwitchName = ''
                        HasMountedIso = $false
                        MountedIsoPath = ''
                    }
                }
            ) | ConvertTo-Json -Depth 4 -Compress
            """;

        var rows = await InvokeJsonArrayAsync(VmInventoryScript, cancellationToken);
        if (rows.Count == 0)
        {
            rows = await InvokeJsonArrayAsync(fallbackScript, cancellationToken);
        }

        return rows.Select(row => new HyperVVmInfo
        {
            Name = GetString(row, "Name"),
            VmId = GetString(row, "VmId"),
            State = GetString(row, "State"),
            Status = GetString(row, "Status"),
            CurrentSwitchName = GetString(row, "CurrentSwitchName"),
            HasMountedIso = GetBoolean(row, "HasMountedIso"),
            MountedIsoPath = GetString(row, "MountedIsoPath")
        }).ToList();
    }

    public async Task<HyperVVmInfo?> GetVmAsync(string vmName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        var script =
            "$vmName = " + ToPsSingleQuoted(vmName) + "; " +
            "$vm = Get-VM -Name $vmName -ErrorAction SilentlyContinue; " +
            "if ($null -eq $vm) { return }; " +
            "$adapter = Get-VMNetworkAdapter -VMName $vm.Name -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "$dvd = Get-VMDvdDrive -VMName $vm.Name -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "$dvdPath = if ($null -ne $dvd -and -not [string]::IsNullOrWhiteSpace($dvd.Path)) { $dvd.Path } else { '' }; " +
            "[pscustomobject]@{ " +
            "  Name = $vm.Name; " +
            "  VmId = if ($null -ne $vm.VMId) { $vm.VMId.Guid } else { '' }; " +
            "  State = $vm.State.ToString(); " +
            "  Status = $vm.Status; " +
            "  CurrentSwitchName = if ($null -ne $adapter -and $null -ne $adapter.SwitchName) { $adapter.SwitchName } else { '' }; " +
            "  HasMountedIso = -not [string]::IsNullOrWhiteSpace($dvdPath); " +
            "  MountedIsoPath = $dvdPath " +
            "} | ConvertTo-Json -Depth 4 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        var row = rows.FirstOrDefault();
        if (row.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        return new HyperVVmInfo
        {
            Name = GetString(row, "Name"),
            VmId = GetString(row, "VmId"),
            State = GetString(row, "State"),
            Status = GetString(row, "Status"),
            CurrentSwitchName = GetString(row, "CurrentSwitchName"),
            HasMountedIso = GetBoolean(row, "HasMountedIso"),
            MountedIsoPath = GetString(row, "MountedIsoPath")
        };
    }

    // Fetch the adapter and switch inventory in one module import. Never resolve a
    // guest read by display name, especially while the host inventory is warming up.
    internal static string GuestNetworkScript(Guid vmId, bool includeSwitches) => $$"""
        $vm = Get-VM -Id ([guid]'{{vmId:D}}') -ErrorAction Stop
        $adapters = @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop | ForEach-Object {
            [pscustomobject]@{
                Name = [string]$_.Name
                SwitchName = [string]$_.SwitchName
                MacAddress = [string]$_.MacAddress
                IpAddresses = @($_.IPAddresses | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            }
        })
        $switches = @()
        if ({{(includeSwitches ? "$true" : "$false")}}) {
            $switches = @(Get-VMSwitch -ErrorAction Stop | ForEach-Object {
                [pscustomobject]@{
                    Name = [string]$_.Name
                    SwitchType = [string]$_.SwitchType
                    NetAdapterInterfaceDescription = [string]$_.NetAdapterInterfaceDescription
                }
            })
        }
        [pscustomobject]@{
            VmName = [string]$vm.Name
            VmId = [string]$vm.Id
            Adapters = $adapters
            Switches = $switches
        } | ConvertTo-Json -Depth 6 -Compress
        """;

    public async Task<GuestVmNetworkOverviewResult> ReadGuestNetworkAsync(Guid vmId, bool includeSwitches, CancellationToken cancellationToken)
    {
        if (vmId == Guid.Empty) throw new ArgumentException("VM-ID fehlt.", nameof(vmId));
        var json = await InvokePowerShellAsync(GuestNetworkScript(vmId, includeSwitches), cancellationToken);
        var result = JsonSerializer.Deserialize<GuestVmNetworkOverviewResult>(json);
        if (result is null || !Guid.TryParse(result.VmId, out var actual) || actual != vmId)
            throw new InvalidDataException("Die Netzwerkdaten gehören nicht zur anfragenden VM.");
        return result;
    }

    public async Task<HyperVVmInfo?> GetVmByIdAsync(string vmId, CancellationToken cancellationToken)
    {
        var normalizedVmId = (vmId ?? string.Empty).Trim().Trim('{', '}');
        if (!Guid.TryParse(normalizedVmId, out var parsedVmId))
        {
            return null;
        }

        var vmGuid = parsedVmId.ToString("D");
        var script =
            "$vmGuid = [guid]" + ToPsSingleQuoted(vmGuid) + "; " +
            "$vm = Get-VM -Id $vmGuid -ErrorAction SilentlyContinue; " +
            "if ($null -eq $vm) { return }; " +
            "$adapter = Get-VMNetworkAdapter -VMName $vm.Name -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "$dvd = Get-VMDvdDrive -VMName $vm.Name -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "$dvdPath = if ($null -ne $dvd -and -not [string]::IsNullOrWhiteSpace($dvd.Path)) { $dvd.Path } else { '' }; " +
            "[pscustomobject]@{ " +
            "  Name = $vm.Name; " +
            "  VmId = if ($null -ne $vm.VMId) { $vm.VMId.Guid } else { '' }; " +
            "  State = $vm.State.ToString(); " +
            "  Status = $vm.Status; " +
            "  CurrentSwitchName = if ($null -ne $adapter -and $null -ne $adapter.SwitchName) { $adapter.SwitchName } else { '' }; " +
            "  HasMountedIso = -not [string]::IsNullOrWhiteSpace($dvdPath); " +
            "  MountedIsoPath = $dvdPath " +
            "} | ConvertTo-Json -Depth 4 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        var row = rows.FirstOrDefault();
        if (row.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        return new HyperVVmInfo
        {
            Name = GetString(row, "Name"),
            VmId = GetString(row, "VmId"),
            State = GetString(row, "State"),
            Status = GetString(row, "Status"),
            CurrentSwitchName = GetString(row, "CurrentSwitchName"),
            HasMountedIso = GetBoolean(row, "HasMountedIso"),
            MountedIsoPath = GetString(row, "MountedIsoPath")
        };
    }

    public async Task<IReadOnlyList<VmHostResourcePacket>> GetVmHostResourceMetricsAsync(CancellationToken cancellationToken)
    {
        const string script = """
            @(
                Get-VM | ForEach-Object {
                    $assignedGb = if ($null -ne $_.MemoryAssigned -and $_.MemoryAssigned -gt 0) { [Math]::Round(([double]$_.MemoryAssigned / 1GB), 2) } else { 0 }
                    $startupGb = if ($null -ne $_.MemoryStartup -and $_.MemoryStartup -gt 0) { [Math]::Round(([double]$_.MemoryStartup / 1GB), 2) } else { 0 }
                    $maximumGb = if ($_.DynamicMemoryEnabled -and $null -ne $_.MemoryMaximum -and $_.MemoryMaximum -gt 0) { [Math]::Round(([double]$_.MemoryMaximum / 1GB), 2) } else { $startupGb }
                    $totalGb = if ($startupGb -gt 0) { $startupGb } elseif ($assignedGb -gt 0) { $assignedGb } else { $maximumGb }
                    if ($totalGb -lt $assignedGb) { $totalGb = $assignedGb }

                    [pscustomobject]@{
                        Name = $_.Name
                        VmId = if ($null -ne $_.VMId) { $_.VMId.Guid } else { '' }
                        CpuPercent = [double]$_.CPUUsage
                        RamUsedGb = [double]$assignedGb
                        RamTotalGb = [double]$totalGb
                        SampledAtUtc = [DateTime]::UtcNow.ToString('O')
                    }
                }
            ) | ConvertTo-Json -Depth 4 -Compress
            """;

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        return rows.Select(row => new VmHostResourcePacket
        {
            VmName = GetString(row, "Name"),
            VmId = GetString(row, "VmId"),
            CpuPercent = GetDouble(row, "CpuPercent"),
            RamUsedGb = GetDouble(row, "RamUsedGb"),
            RamTotalGb = GetDouble(row, "RamTotalGb"),
            SampledAtUtc = GetString(row, "SampledAtUtc")
        }).ToList();
    }

    public Task StartVmAsync(string vmName, CancellationToken cancellationToken) =>
        InvokeNonQueryAsync($"Start-VM -VMName {ToPsSingleQuoted(vmName)} -Confirm:$false", cancellationToken);

    public Task StopVmGracefulAsync(string vmName, CancellationToken cancellationToken) =>
        InvokeNonQueryAsync($"Stop-VM -VMName {ToPsSingleQuoted(vmName)} -Confirm:$false", cancellationToken);

    public Task TurnOffVmAsync(string vmName, CancellationToken cancellationToken) =>
        InvokeNonQueryAsync($"Stop-VM -VMName {ToPsSingleQuoted(vmName)} -TurnOff -Confirm:$false", cancellationToken);

    public Task RestartVmAsync(string vmName, CancellationToken cancellationToken) =>
        InvokeNonQueryAsync($"Restart-VM -VMName {ToPsSingleQuoted(vmName)} -Force -Confirm:$false", cancellationToken);

    public async Task RemoveVmAsync(string vmName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        var script =
            "$vmName = " + ToPsSingleQuoted(vmName) + "; " +
            "$vm = Get-VM -Name $vmName -ErrorAction Stop; " +
            "Remove-VM -VM $vm -Force -Confirm:$false";

        try
        {
            await InvokeNonQueryAsync(script, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            await InvokeElevatedPowerShellAsync(script, "VM entfernen", cancellationToken);
        }
    }

    public Task RenameVmAsync(string vmName, string newVmName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        if (string.IsNullOrWhiteSpace(newVmName))
        {
            throw new ArgumentException("Neuer VM-Name darf nicht leer sein.", nameof(newVmName));
        }

        return InvokeNonQueryAsync(
            $"Rename-VM -Name {ToPsSingleQuoted(vmName)} -NewName {ToPsSingleQuoted(newVmName)} -Confirm:$false",
            cancellationToken);
    }

    public async Task<VmComputeSettingsInfo> GetVmComputeSettingsAsync(string vmName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        var script =
            "$vmName = " + ToPsSingleQuoted(vmName) + "; " +
            "$vm = Get-VM -Name $vmName -ErrorAction Stop; " +
            "$vmProcessor = Get-VMProcessor -VMName $vmName -ErrorAction Stop; " +
            "$vmMemory = Get-VMMemory -VMName $vmName -ErrorAction Stop; " +
            "$vmHost = Get-VMHost -ErrorAction SilentlyContinue; " +
            "$hostLogicalProcessors = 0; " +
            "if ($null -ne $vmHost -and $null -ne $vmHost.LogicalProcessorCount) { $hostLogicalProcessors = [int]$vmHost.LogicalProcessorCount }; " +
            "if ($hostLogicalProcessors -le 0) { $hostLogicalProcessors = [Environment]::ProcessorCount }; " +
            "$hostTotalMemoryBytes = 0L; " +
            "try { " +
            "  $computerSystem = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop; " +
            "  if ($null -ne $computerSystem -and $null -ne $computerSystem.TotalPhysicalMemory) { $hostTotalMemoryBytes = [int64]$computerSystem.TotalPhysicalMemory } " +
            "} catch { }; " +
            "if ($hostTotalMemoryBytes -le 0) { $hostTotalMemoryBytes = [int64](8GB) }; " +
            "$hostTotalMemoryGb = [int][Math]::Floor($hostTotalMemoryBytes / 1GB); " +
            "if ($hostTotalMemoryGb -lt 1) { $hostTotalMemoryGb = 1 }; " +
            "$recommendedMaxMemoryGb = [int][Math]::Floor(($hostTotalMemoryGb * 0.9)); " +
            "if ($recommendedMaxMemoryGb -lt 1) { $recommendedMaxMemoryGb = 1 }; " +
            "if ($recommendedMaxMemoryGb -gt $hostTotalMemoryGb) { $recommendedMaxMemoryGb = $hostTotalMemoryGb }; " +
            "$cpuCount = [int]$vmProcessor.Count; " +
            "if ($cpuCount -lt 1) { $cpuCount = 1 }; " +
            "$startupMemoryGb = [int][Math]::Round(([double]$vmMemory.Startup / 1GB), 0, [System.MidpointRounding]::AwayFromZero); " +
            "if ($startupMemoryGb -lt 1) { $startupMemoryGb = 1 }; " +
            "$result = [pscustomobject]@{ " +
            "  CpuCount = $cpuCount; " +
            "  StartupMemoryGb = $startupMemoryGb; " +
            "  DynamicMemoryEnabled = [bool]$vmMemory.DynamicMemoryEnabled; " +
            "  MinCpuCount = 1; " +
            "  MaxCpuCount = [int][Math]::Max(1, $hostLogicalProcessors); " +
            "  MinStartupMemoryGb = 1; " +
            "  MaxStartupMemoryGb = [int][Math]::Max(1, $recommendedMaxMemoryGb); " +
            "  HostLogicalProcessorCount = [int][Math]::Max(1, $hostLogicalProcessors); " +
            "  HostTotalMemoryGb = [int][Math]::Max(1, $hostTotalMemoryGb) " +
            "}; " +
            "@($result) | ConvertTo-Json -Depth 4 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        var row = rows.FirstOrDefault();
        if (row.ValueKind == JsonValueKind.Undefined)
        {
            return new VmComputeSettingsInfo();
        }

        var minCpu = (int)Math.Max(1, GetInt64(row, "MinCpuCount"));
        var maxCpu = (int)Math.Max(minCpu, GetInt64(row, "MaxCpuCount"));
        var minRam = (int)Math.Max(1, GetInt64(row, "MinStartupMemoryGb"));
        var maxRam = (int)Math.Max(minRam, GetInt64(row, "MaxStartupMemoryGb"));

        return new VmComputeSettingsInfo
        {
            CpuCount = (int)Math.Clamp(GetInt64(row, "CpuCount"), minCpu, maxCpu),
            StartupMemoryGb = (int)Math.Clamp(GetInt64(row, "StartupMemoryGb"), minRam, maxRam),
            DynamicMemoryEnabled = GetBoolean(row, "DynamicMemoryEnabled"),
            MinCpuCount = minCpu,
            MaxCpuCount = maxCpu,
            MinStartupMemoryGb = minRam,
            MaxStartupMemoryGb = maxRam,
            HostLogicalProcessorCount = (int)Math.Max(1, GetInt64(row, "HostLogicalProcessorCount")),
            HostTotalMemoryGb = (int)Math.Max(1, GetInt64(row, "HostTotalMemoryGb"))
        };
    }

    public async Task SetVmComputeSettingsAsync(string vmName, int cpuCount, int startupMemoryGb, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        var normalizedCpu = Math.Max(1, cpuCount);
        var normalizedStartupMemoryGb = Math.Max(1, startupMemoryGb);

        var script =
            "$vmName = " + ToPsSingleQuoted(vmName) + "; " +
            "$cpuCount = " + normalizedCpu.ToString(CultureInfo.InvariantCulture) + "; " +
            "$startupBytes = " + normalizedStartupMemoryGb.ToString(CultureInfo.InvariantCulture) + "GB; " +
            "Set-VMProcessor -VMName $vmName -Count $cpuCount -ErrorAction Stop; " +
            "Set-VMMemory -VMName $vmName -StartupBytes $startupBytes -ErrorAction Stop";

        try
        {
            await InvokeNonQueryAsync(script, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            await InvokeElevatedPowerShellAsync(script, "CPU/RAM-Änderung", cancellationToken);
        }
    }

    public async Task MountVmIsoAsync(string vmName, string isoPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        if (string.IsNullOrWhiteSpace(isoPath))
        {
            throw new ArgumentException("ISO-Pfad darf nicht leer sein.", nameof(isoPath));
        }

        var preparedIsoPath = PrepareIsoPathForHyperV(isoPath);

        var script =
            "$vmName = " + ToPsSingleQuoted(vmName) + "; " +
            "$isoPath = " + ToPsSingleQuoted(preparedIsoPath) + "; " +
            "if (-not (Test-Path -LiteralPath $isoPath -PathType Leaf)) { throw 'ISO-Datei wurde nicht gefunden.' }; " +
            "$dvd = Get-VMDvdDrive -VMName $vmName -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "if ($null -eq $dvd) { " +
            "  Add-VMDvdDrive -VMName $vmName -Path $isoPath -ErrorAction Stop | Out-Null; " +
            "} else { " +
            "  Set-VMDvdDrive -VMName $vmName -ControllerNumber $dvd.ControllerNumber -ControllerLocation $dvd.ControllerLocation -Path $isoPath -ErrorAction Stop | Out-Null; " +
            "}";

        await MountVmIsoWithElevationFallbackAsync(script, cancellationToken);
    }

    public async Task UnmountVmIsoAsync(string vmName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        var script =
            "$vmName = " + ToPsSingleQuoted(vmName) + "; " +
            "$dvd = Get-VMDvdDrive -VMName $vmName -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "if ($null -eq $dvd) { return }; " +
            "Set-VMDvdDrive -VMName $vmName -ControllerNumber $dvd.ControllerNumber -ControllerLocation $dvd.ControllerLocation -Path $null -ErrorAction Stop | Out-Null";

        try
        {
            await InvokeNonQueryAsync(script, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            await InvokeElevatedPowerShellAsync(script, "ISO auswerfen", cancellationToken);
        }
    }

    private static string PrepareIsoPathForHyperV(string isoPath)
    {
        var normalized = (isoPath ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("ISO-Pfad darf nicht leer sein.", nameof(isoPath));
        }

        if (!File.Exists(normalized))
        {
            throw new FileNotFoundException("ISO-Datei wurde nicht gefunden.", normalized);
        }

        if (!IsUncPath(normalized))
        {
            return normalized;
        }

        try
        {
            var sourceInfo = new FileInfo(normalized);
            var fileName = sourceInfo.Name;
            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw new InvalidOperationException("Dateiname aus UNC-ISO-Pfad konnte nicht ermittelt werden.");
            }

            var cacheRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HyperTool",
                "IsoCache");
            Directory.CreateDirectory(cacheRoot);

            var hashInput = $"{sourceInfo.FullName}|{sourceInfo.Length}|{sourceInfo.LastWriteTimeUtc.Ticks}";
            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(hashInput));
            var hash = Convert.ToHexString(hashBytes)[..12];

            var safeBaseName = Path.GetFileNameWithoutExtension(fileName);
            var extension = Path.GetExtension(fileName);
            var cachedFileName = string.IsNullOrWhiteSpace(extension)
                ? $"{safeBaseName}_{hash}"
                : $"{safeBaseName}_{hash}{extension}";
            var cachedIsoPath = Path.Combine(cacheRoot, cachedFileName);

            if (!File.Exists(cachedIsoPath))
            {
                File.Copy(sourceInfo.FullName, cachedIsoPath, overwrite: false);
            }

            return cachedIsoPath;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "ISO liegt auf einer Netzwerkfreigabe und konnte nicht lokal zwischengespeichert werden. " +
                "Bitte ISO lokal auf dem Host ablegen oder Freigabe-/NTFS-Rechte pruefen.",
                ex);
        }
    }

    private static bool IsUncPath(string path)
    {
        return path.StartsWith("\\\\", StringComparison.OrdinalIgnoreCase);
    }

    private async Task MountVmIsoWithElevationFallbackAsync(string script, CancellationToken cancellationToken)
    {
        try
        {
            await InvokeNonQueryAsync(script, cancellationToken);
            return;
        }
        catch (UnauthorizedAccessException)
        {
            // If Hyper-V rejects the current token, retry once via elevated PowerShell (UAC prompt).
            await InvokeElevatedPowerShellAsync(script, "ISO-Einbindung", cancellationToken);
        }
    }

    private static async Task InvokeElevatedPowerShellAsync(string script, string operationName, CancellationToken cancellationToken)
    {
        string? tempScriptPath = null;
        string? tempErrorPath = null;
        try
        {
            var safeOperationName = string.IsNullOrWhiteSpace(operationName) ? "Aktion" : operationName;
            tempScriptPath = Path.Combine(Path.GetTempPath(), $"HyperTool.Elevated.{Guid.NewGuid():N}.ps1");
            tempErrorPath = Path.Combine(Path.GetTempPath(), $"HyperTool.Elevated.{Guid.NewGuid():N}.error.txt");

            var escapedErrorPath = (tempErrorPath ?? string.Empty).Replace("'", "''");
            var scriptBuilder = new StringBuilder();
            scriptBuilder.AppendLine("$ErrorActionPreference = 'Stop'");
            scriptBuilder.AppendLine("try {");
            scriptBuilder.AppendLine("  Import-Module Hyper-V -ErrorAction Stop");
            scriptBuilder.AppendLine("  " + script);
            scriptBuilder.AppendLine("  exit 0");
            scriptBuilder.AppendLine("} catch {");
            scriptBuilder.AppendLine($"  $_ | Out-File -LiteralPath '{escapedErrorPath}' -Encoding utf8 -Force");
            scriptBuilder.AppendLine($"  if ($_.InvocationInfo -and $_.InvocationInfo.PositionMessage) {{ $_.InvocationInfo.PositionMessage | Out-File -LiteralPath '{escapedErrorPath}' -Encoding utf8 -Append }}");
            scriptBuilder.AppendLine("  exit 1");
            scriptBuilder.AppendLine("}");

            File.WriteAllText(tempScriptPath, scriptBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                        Arguments = "-NoProfile -NonInteractive -File \"" + tempScriptPath + "\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            WindowsSessionEnd.CheckCommandStart(cancellationToken);
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Erhöhter PowerShell-Prozess konnte nicht gestartet werden.");

            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0)
            {
                var errorDetails = string.Empty;
                if (!string.IsNullOrWhiteSpace(tempErrorPath) && File.Exists(tempErrorPath))
                {
                    errorDetails = File.ReadAllText(tempErrorPath).Trim();
                }

                if (string.IsNullOrWhiteSpace(errorDetails))
                {
                    throw new InvalidOperationException($"{safeOperationName} mit Adminrechten fehlgeschlagen (ExitCode {process.ExitCode}).");
                }

                throw new InvalidOperationException($"{safeOperationName} mit Adminrechten fehlgeschlagen: {errorDetails}");
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            var safeOperationName = string.IsNullOrWhiteSpace(operationName) ? "Aktion" : operationName;
            throw new UnauthorizedAccessException($"{safeOperationName} abgebrochen: UAC-Bestätigung wurde abgelehnt.");
        }
        finally
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(tempScriptPath) && File.Exists(tempScriptPath))
                {
                    File.Delete(tempScriptPath);
                }
            }
            catch
            {
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(tempErrorPath) && File.Exists(tempErrorPath))
                {
                    File.Delete(tempErrorPath);
                }
            }
            catch
            {
            }
        }
    }

    public async Task<IReadOnlyList<HyperVSwitchInfo>> GetVmSwitchesAsync(CancellationToken cancellationToken)
    {
        const string script = """
            @(
                Get-VMSwitch | ForEach-Object {
                    [pscustomobject]@{
                        Name = if ($null -ne $_.Name) { $_.Name } else { '' }
                        SwitchType = if ($null -ne $_.SwitchType) { $_.SwitchType.ToString() } else { '' }
                        NetAdapterInterfaceDescription = if ($null -ne $_.NetAdapterInterfaceDescription) { $_.NetAdapterInterfaceDescription } else { '' }
                        AllowManagementOS = if ($null -ne $_.AllowManagementOS) { [bool]$_.AllowManagementOS } else { $true }
                    }
                }
            ) | ConvertTo-Json -Depth 4 -Compress
            """;

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        return rows.Select(row => new HyperVSwitchInfo
        {
            Name = GetString(row, "Name"),
            SwitchType = GetString(row, "SwitchType"),
            NetAdapterInterfaceDescription = GetString(row, "NetAdapterInterfaceDescription"),
            AllowManagementOs = GetBoolean(row, "AllowManagementOS")
        }).ToList();
    }

    public Task CreateVmSwitchAsync(string switchName, string switchType, string? netAdapterName, bool allowManagementOs, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(switchName))
        {
            throw new ArgumentException("Switch-Name darf nicht leer sein.", nameof(switchName));
        }

        var normalizedType = NormalizeSwitchType(switchType);
        var normalizedName = switchName.Trim();
        var normalizedAdapter = (netAdapterName ?? string.Empty).Trim();

        string script;
        if (string.Equals(normalizedType, "External", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(normalizedAdapter))
            {
                throw new ArgumentException("Für einen External-Switch ist ein Host-Adapter erforderlich.", nameof(netAdapterName));
            }

            script =
                "$switchName = " + ToPsSingleQuoted(normalizedName) + "; " +
                "$netAdapterName = " + ToPsSingleQuoted(normalizedAdapter) + "; " +
                "$allowManagement = " + (allowManagementOs ? "$true" : "$false") + "; " +
                "$existing = Get-VMSwitch -Name $switchName -ErrorAction SilentlyContinue; " +
                "if ($null -ne $existing) { throw \"Ein Switch mit diesem Namen existiert bereits.\" }; " +
                "$adapter = Get-NetAdapter -Name $netAdapterName -ErrorAction SilentlyContinue | Select-Object -First 1; " +
                "if ($null -eq $adapter) { throw \"Der gewählte Host-Adapter wurde nicht gefunden.\" }; " +
                "New-VMSwitch -Name $switchName -SwitchType External -NetAdapterName $netAdapterName -AllowManagementOS:$allowManagement -ErrorAction Stop | Out-Null";
        }
        else
        {
            script =
                "$switchName = " + ToPsSingleQuoted(normalizedName) + "; " +
                "$switchType = " + ToPsSingleQuoted(normalizedType) + "; " +
                "$existing = Get-VMSwitch -Name $switchName -ErrorAction SilentlyContinue; " +
                "if ($null -ne $existing) { throw \"Ein Switch mit diesem Namen existiert bereits.\" }; " +
                "New-VMSwitch -Name $switchName -SwitchType $switchType -ErrorAction Stop | Out-Null";
        }

        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public Task UpdateVmSwitchAsync(string currentSwitchName, string newSwitchName, string switchType, string? netAdapterName, bool allowManagementOs, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentSwitchName))
        {
            throw new ArgumentException("Aktueller Switch-Name darf nicht leer sein.", nameof(currentSwitchName));
        }

        if (string.IsNullOrWhiteSpace(newSwitchName))
        {
            throw new ArgumentException("Neuer Switch-Name darf nicht leer sein.", nameof(newSwitchName));
        }

        var normalizedCurrent = currentSwitchName.Trim();
        var normalizedNew = newSwitchName.Trim();
        var normalizedType = NormalizeSwitchType(switchType);
        var normalizedAdapter = (netAdapterName ?? string.Empty).Trim();

        if (string.Equals(normalizedType, "External", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(normalizedAdapter))
        {
            throw new ArgumentException("Für einen External-Switch ist ein Host-Adapter erforderlich.", nameof(netAdapterName));
        }

        var script =
            "$currentName = " + ToPsSingleQuoted(normalizedCurrent) + "; " +
            "$newName = " + ToPsSingleQuoted(normalizedNew) + "; " +
            "$targetType = " + ToPsSingleQuoted(normalizedType) + "; " +
            "$targetAdapter = " + ToPsSingleQuoted(normalizedAdapter) + "; " +
            "$allowManagement = " + (allowManagementOs ? "$true" : "$false") + "; " +
            "$switch = Get-VMSwitch -Name $currentName -ErrorAction Stop; " +
            "$currentType = if ($null -ne $switch.SwitchType) { $switch.SwitchType.ToString() } else { '' }; " +
            "$currentAdapterDescription = if ($null -ne $switch.NetAdapterInterfaceDescription) { $switch.NetAdapterInterfaceDescription.Trim() } else { '' }; " +
            "$targetAdapterDescription = ''; " +
            "if ($targetType -eq 'External') { " +
            "  $adapter = Get-NetAdapter -Name $targetAdapter -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "  if ($null -eq $adapter) { throw 'Der gewählte Host-Adapter wurde nicht gefunden.' }; " +
            "  $targetAdapterDescription = if ($null -ne $adapter.InterfaceDescription) { $adapter.InterfaceDescription.Trim() } else { '' }; " +
            "}; " +
            "$needsRecreate = ($currentType -ne $targetType); " +
            "if (-not $needsRecreate -and $targetType -eq 'External') { " +
            "  if ([string]::Compare($currentAdapterDescription, $targetAdapterDescription, $true) -ne 0) { $needsRecreate = $true }; " +
            "  if ([bool]$switch.AllowManagementOS -ne $allowManagement) { $needsRecreate = $true }; " +
            "}; " +
            "if (-not $needsRecreate -and [string]::Compare($currentName, $newName, $true) -ne 0) { " +
            "  $exists = Get-VMSwitch -Name $newName -ErrorAction SilentlyContinue; " +
            "  if ($null -ne $exists) { throw 'Ein Switch mit diesem Namen existiert bereits.' }; " +
            "  Rename-VMSwitch -Name $currentName -NewName $newName -ErrorAction Stop; " +
            "  return; " +
            "}; " +
            "if (-not $needsRecreate) { return }; " +
            "$connectedAdapters = @(Get-VMNetworkAdapter -ErrorAction SilentlyContinue | Where-Object { $_.SwitchName -ceq $currentName }); " +
            "$adapterSnapshot = @($connectedAdapters | ForEach-Object { [pscustomobject]@{ VmName = $_.VMName; AdapterName = $_.Name } }); " +
            "Disconnect-VMNetworkAdapter -VMNetworkAdapter $connectedAdapters -ErrorAction SilentlyContinue; " +
            "Remove-VMSwitch -Name $currentName -Force -ErrorAction Stop; " +
            "if ($targetType -eq 'External') { " +
            "  New-VMSwitch -Name $newName -SwitchType External -NetAdapterName $targetAdapter -AllowManagementOS:$allowManagement -ErrorAction Stop | Out-Null; " +
            "} else { " +
            "  New-VMSwitch -Name $newName -SwitchType $targetType -ErrorAction Stop | Out-Null; " +
            "}; " +
            "foreach ($entry in $adapterSnapshot) { " +
            "  if ($null -ne $entry -and -not [string]::IsNullOrWhiteSpace($entry.VmName)) { " +
            "    if ([string]::IsNullOrWhiteSpace($entry.AdapterName)) { " +
            "      Connect-VMNetworkAdapter -VMName $entry.VmName -SwitchName $newName -ErrorAction SilentlyContinue; " +
            "    } else { " +
            "      Connect-VMNetworkAdapter -VMName $entry.VmName -Name $entry.AdapterName -SwitchName $newName -ErrorAction SilentlyContinue; " +
            "    } " +
            "  } " +
            "}";

        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public Task RemoveVmSwitchAsync(string switchName, bool force, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(switchName))
        {
            throw new ArgumentException("Switch-Name darf nicht leer sein.", nameof(switchName));
        }

        var script =
            "$switchName = " + ToPsSingleQuoted(switchName.Trim()) + "; " +
            "$switch = Get-VMSwitch -Name $switchName -ErrorAction Stop; " +
            "if ($switch.Name -ceq 'Default Switch') { throw 'Der Default Switch darf nicht gelöscht werden.' }; " +
            "$connected = @(Get-VMNetworkAdapter -ErrorAction SilentlyContinue | Where-Object { $_.SwitchName -ceq $switchName }); " +
            "if (-not " + (force ? "$true" : "$false") + " -and $connected.Count -gt 0) { throw 'Switch ist noch mit VM-Adaptern verbunden.' }; " +
            "if ($connected.Count -gt 0) { Disconnect-VMNetworkAdapter -VMNetworkAdapter $connected -ErrorAction SilentlyContinue }; " +
            "Remove-VMSwitch -Name $switchName -Force -ErrorAction Stop";

        return InvokeNonQueryAsync(script, cancellationToken);
    }

    private static string NormalizeSwitchType(string? switchType)
    {
        var normalized = (switchType ?? string.Empty).Trim();
        if (normalized.Equals("External", StringComparison.OrdinalIgnoreCase))
        {
            return "External";
        }

        if (normalized.Equals("Internal", StringComparison.OrdinalIgnoreCase))
        {
            return "Internal";
        }

        if (normalized.Equals("Private", StringComparison.OrdinalIgnoreCase))
        {
            return "Private";
        }

        throw new ArgumentException("Ungültiger Switch-Typ. Erlaubt: External, Internal, Private.", nameof(switchType));
    }

    public async Task<IReadOnlyList<HyperVVmNetworkAdapterInfo>> GetVmNetworkAdaptersAsync(string vmName, CancellationToken cancellationToken)
    {
        var script =
            $"@(Get-VMNetworkAdapter -VMName {ToPsSingleQuoted(vmName)} -ErrorAction SilentlyContinue | " +
            "ForEach-Object { [pscustomobject]@{ Name = if ($null -ne $_.Name) { $_.Name } else { '' }; " +
            "SwitchName = if ($null -ne $_.SwitchName) { $_.SwitchName } else { '' }; " +
            "MacAddress = if ($null -ne $_.MacAddress) { $_.MacAddress } else { '' }; " +
            "IpAddresses = @($_.IPAddresses | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) } }) | ConvertTo-Json -Depth 6 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        return rows.Select(row => new HyperVVmNetworkAdapterInfo
        {
            Name = GetString(row, "Name"),
            SwitchName = GetString(row, "SwitchName"),
            MacAddress = GetString(row, "MacAddress"),
            IpAddresses = GetStringList(row, "IpAddresses")
        }).ToList();
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<HyperVVmNetworkAdapterInfo>>> GetAllVmNetworkAdaptersAsync(CancellationToken cancellationToken)
    {
        const string script = "@(" +
                              "Get-VM -ErrorAction SilentlyContinue | ForEach-Object { " +
                              "  $vmName = if ($null -ne $_.Name) { $_.Name } else { '' }; " +
                              "  if ([string]::IsNullOrWhiteSpace($vmName)) { return }; " +
                              "  Get-VMNetworkAdapter -VMName $vmName -ErrorAction SilentlyContinue | ForEach-Object { " +
                              "    [pscustomobject]@{ " +
                              "      VmName = $vmName; " +
                              "      Name = if ($null -ne $_.Name) { $_.Name } else { '' }; " +
                              "      SwitchName = if ($null -ne $_.SwitchName) { $_.SwitchName } else { '' }; " +
                              "      MacAddress = if ($null -ne $_.MacAddress) { $_.MacAddress } else { '' }; " +
                              "      IpAddresses = @($_.IPAddresses | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) " +
                              "    } " +
                              "  } " +
                              "}" +
                              ") | ConvertTo-Json -Depth 6 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        var grouped = new Dictionary<string, List<HyperVVmNetworkAdapterInfo>>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var vmName = GetString(row, "VmName").Trim();
            if (string.IsNullOrWhiteSpace(vmName))
            {
                continue;
            }

            if (!grouped.TryGetValue(vmName, out var vmAdapters))
            {
                vmAdapters = [];
                grouped[vmName] = vmAdapters;
            }

            vmAdapters.Add(new HyperVVmNetworkAdapterInfo
            {
                Name = GetString(row, "Name"),
                SwitchName = GetString(row, "SwitchName"),
                MacAddress = GetString(row, "MacAddress"),
                IpAddresses = GetStringList(row, "IpAddresses")
            });
        }

        return grouped.ToDictionary(
            static pair => pair.Key,
            static pair => (IReadOnlyList<HyperVVmNetworkAdapterInfo>)pair.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task<string?> GetVmCurrentSwitchNameAsync(string vmName, CancellationToken cancellationToken)
    {
        var script = $"$adapter = Get-VMNetworkAdapter -VMName {ToPsSingleQuoted(vmName)} -ErrorAction SilentlyContinue | Select-Object -First 1; if ($null -eq $adapter -or $null -eq $adapter.SwitchName) {{ '' }} else {{ $adapter.SwitchName }}";

        var value = await InvokePowerShellAsync(script, cancellationToken);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public async Task<bool> ConnectVmNetworkAdapterAsync(string vmName, string switchName, string? adapterName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(switchName);
        var output = await InvokePowerShellAsync(BuildSwitchScript(vmName, adapterName, switchName), cancellationToken);
        return output.Trim() == "Changed";
    }

    public Task DisconnectVmNetworkAdapterAsync(string vmName, string? adapterName, CancellationToken cancellationToken)
        => InvokeNonQueryAsync(BuildSwitchScript(vmName, adapterName, null), cancellationToken);

    private static string Literal(string value) =>
            $"[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{Convert.ToBase64String(Encoding.UTF8.GetBytes(value))}'))";
    private static string SelectAdapter(string vmName, string? adapterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vmName);
        return $$"""
            $vm = {{Literal(vmName)}}
            $nic = {{Literal(adapterName ?? "")}}
            $cards = @(Get-VMNetworkAdapter -VMName $vm | Where-Object {
                $_.VMName -eq $vm -and (!$nic -or $_.Name -eq $nic)
            })
            if ($cards.Count -ne 1) { throw 'Netzwerkkarte fehlt oder ist nicht eindeutig. Bitte genau eine Karte auswählen.' }
            $card = $cards[0]
            """;
    }

    internal static string BuildSwitchScript(string vmName, string? adapterName, string? switchName)
    {
        return SelectAdapter(vmName, adapterName) + "\n" + $$"""
            $target = {{Literal(switchName ?? "")}}
            if ([string]$card.SwitchName -eq $target) { 'Unchanged'; return }
            if ($target) {
                $switches = @(Get-VMSwitch | Where-Object { $_.Name -eq $target })
                if ($switches.Count -ne 1) { throw 'Switch fehlt oder ist nicht eindeutig. Bitte Switches neu laden.' }
                Connect-VMNetworkAdapter -VMNetworkAdapter $card -VMSwitch $switches[0]
            } else {
                Disconnect-VMNetworkAdapter -VMNetworkAdapter $card
            }
            'Changed'
            """;
    }

    public Task RenameVmNetworkAdapterAsync(string vmName, string adapterName, string newAdapterName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(adapterName))
        {
            throw new ArgumentException("Adaptername darf nicht leer sein.", nameof(adapterName));
        }

        if (string.IsNullOrWhiteSpace(newAdapterName))
        {
            throw new ArgumentException("Neuer Adaptername darf nicht leer sein.", nameof(newAdapterName));
        }

        var script = SelectAdapter(vmName, adapterName) + $"\nRename-VMNetworkAdapter -VMNetworkAdapter $card -NewName ({Literal(newAdapterName)})";
        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public Task AddVmNetworkAdapterAsync(string vmName, string adapterName, string? switchName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        if (string.IsNullOrWhiteSpace(adapterName))
        {
            throw new ArgumentException("Adaptername darf nicht leer sein.", nameof(adapterName));
        }

        var script = $$"""
            $name = {{Literal(vmName)}}
            $vm = @(Get-VM -Name $name | Where-Object { $_.Name -eq $name })
            if ($vm.Count -ne 1) { throw 'VM fehlt oder ist nicht eindeutig.' }
            $nic = {{Literal(adapterName)}}
            if (Get-VMNetworkAdapter -VM $vm[0] | Where-Object { $_.Name -eq $nic }) { throw 'Dieser Adaptername ist bereits vergeben.' }
            $switchName = {{Literal(switchName?.Trim() ?? "")}}
            if ($switchName) { Add-VMNetworkAdapter -VM $vm[0] -Name $nic -SwitchName $switchName }
            else { Add-VMNetworkAdapter -VM $vm[0] -Name $nic }
            """;

        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public Task RemoveVmNetworkAdapterAsync(string vmName, string adapterName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            throw new ArgumentException("VM-Name darf nicht leer sein.", nameof(vmName));
        }

        if (string.IsNullOrWhiteSpace(adapterName))
        {
            throw new ArgumentException("Adaptername darf nicht leer sein.", nameof(adapterName));
        }

        var script = SelectAdapter(vmName, adapterName) + "\nRemove-VMNetworkAdapter -VMNetworkAdapter $card -Confirm:$false";
        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public async Task<string> GetHostNetworkProfileCategoryAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $profiles = @(
                Get-NetConnectionProfile -ErrorAction SilentlyContinue |
                    Where-Object {
                        ($_.IPv4Connectivity -ne 'Disconnected') -or ($_.IPv6Connectivity -ne 'Disconnected')
                    }
            )

            if ($profiles.Count -eq 0)
            {
                $profiles = @(Get-NetConnectionProfile -ErrorAction SilentlyContinue)
            }

            $categories = @($profiles | ForEach-Object {
                if ($null -ne $_.NetworkCategory) { $_.NetworkCategory.ToString() } else { '' }
            } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

            $unique = @($categories | Sort-Object -Unique)
            if ($unique.Count -gt 1) { 'Mixed' }
            elseif ($unique.Count -eq 1) { $unique[0] }
            else { 'Unknown' }
            """;

        return (await InvokePowerShellAsync(script, cancellationToken, requireHyperVModule: false)).Trim();
    }

    public async Task<bool> GetEnhancedSessionPolicyAsync(CancellationToken cancellationToken)
    {
        var result = await InvokePowerShellAsync("(Get-VMHost).EnableEnhancedSessionMode", cancellationToken);
        return bool.TryParse(result.Trim(), out var allowed) ? allowed
            : throw new InvalidOperationException("Hyper-V hat keinen Sitzungsmodus gemeldet.");
    }

    public async Task SetEnhancedSessionPolicyAsync(bool enabled, CancellationToken cancellationToken)
    {
        var target = enabled ? "$true" : "$false";
        await InvokePowerShellElevatedNonQueryAsync(
            $"Import-Module \"$PSHOME\\Modules\\Hyper-V\"; Set-VMHost -EnableEnhancedSessionMode {target}", cancellationToken);
        if (await GetEnhancedSessionPolicyAsync(cancellationToken) != enabled)
            throw new InvalidOperationException("Hyper-V hat die Änderung der Richtlinie nicht bestätigt.");
    }

    internal static string BuildNetworkProfileScript(HostNetworkAdapterInfo adapter, string category)
    {
        if (category is not ("Private" or "Public") || adapter.NetworkProfileCategory is not ("Private" or "Public")
            || adapter.InterfaceIndex <= 0 || string.IsNullOrWhiteSpace(adapter.AdapterName)
            || string.IsNullOrWhiteSpace(adapter.NetworkProfileName))
            throw new InvalidOperationException("Kein eindeutig änderbares Netzprofil. Bitte die Adapter aktualisieren.");

        // Even network names supplied by a Wi-Fi access point must remain data inside the elevated process.
        static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        return $$"""
            Import-Module "$PSHOME\Modules\NetConnection"
            $aliasName = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{Encode(adapter.AdapterName)}}'))
            $name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{Encode(adapter.NetworkProfileName)}}'))
            function Read-Target {
                $p = @(Get-NetConnectionProfile | Where-Object { $_.InterfaceIndex -eq {{adapter.InterfaceIndex}} })
                if ($p.Count -ne 1 -or $p[0].InterfaceAlias -cne $aliasName -or $p[0].Name -cne $name) { exit 5 }
                if ($p[0].NetworkCategory -eq 'DomainAuthenticated') { exit 6 }
                return $p[0]
            }
            $profile = Read-Target
            if ($profile.NetworkCategory -ne '{{category}}') {
                Set-NetConnectionProfile -InputObject $profile -NetworkCategory {{category}} -Confirm:$false
                for ($i = 0; $i -lt 6; $i++) {
                    if ((Read-Target).NetworkCategory -eq '{{category}}') { exit 0 }
                    Start-Sleep -Milliseconds 250
                }
                exit 7
            }
            """;
    }

    public Task SetHostNetworkProfileCategoryAsync(HostNetworkAdapterInfo adapter, string networkCategory, CancellationToken cancellationToken)
        => InvokePowerShellElevatedNonQueryAsync(BuildNetworkProfileScript(adapter, networkCategory), cancellationToken);

    public async Task<IReadOnlyList<HostNetworkAdapterInfo>> GetHostNetworkAdaptersWithUplinkAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $allProfiles = @(Get-NetConnectionProfile -ErrorAction SilentlyContinue)
            function Resolve-Profile($aliasName, $index) {
                $profiles = @($allProfiles | Where-Object { $_.InterfaceIndex -eq $index })
                if ($profiles.Count -eq 1 -and $profiles[0].InterfaceAlias -eq $aliasName) { return $profiles[0] }
            }

            $items = @(
                Get-NetIPConfiguration -Detailed -ErrorAction SilentlyContinue |
                    Where-Object {
                        $adapter = $_.NetAdapter
                        if ($null -eq $adapter) { return $false }

                        $statusText = if ($null -ne $adapter.Status) { $adapter.Status.ToString() } else { '' }
                        if ([string]::IsNullOrWhiteSpace($statusText)) { $statusText = if ($null -ne $adapter.AdminStatus) { $adapter.AdminStatus.ToString() } else { '' } }
                        if ($statusText -match 'Disabled|Not Present') { return $false }

                        return $true
                    } |
                    ForEach-Object {
                        $adapter = $_.NetAdapter
                        $ipv4Addresses = @($_.IPv4Address | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace($_.IPAddress) })
                        $ipv6Addresses = @($_.IPv6Address | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace($_.IPAddress) -and $_.IPAddress -notlike 'fe80:*' })
                        $ipAddresses = @($ipv4Addresses | ForEach-Object { $_.IPAddress }) + @($ipv6Addresses | ForEach-Object { $_.IPAddress })
                        $prefixes = @($ipv4Addresses | ForEach-Object { '/' + $_.PrefixLength }) + @($ipv6Addresses | ForEach-Object { '/' + $_.PrefixLength })
                        $dnsServers = @($_.DnsServer.ServerAddresses | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

                        $gatewayCandidates = @()
                        if ($null -ne $_.IPv4DefaultGateway -and -not [string]::IsNullOrWhiteSpace($_.IPv4DefaultGateway.NextHop)) { $gatewayCandidates += $_.IPv4DefaultGateway.NextHop }
                        if ($null -ne $_.IPv6DefaultGateway -and -not [string]::IsNullOrWhiteSpace($_.IPv6DefaultGateway.NextHop)) { $gatewayCandidates += $_.IPv6DefaultGateway.NextHop }
                        $gatewayCandidates = @($gatewayCandidates | Select-Object -Unique)

                        $profile = Resolve-Profile $adapter.Name $adapter.ifIndex
                        [pscustomobject]@{
                            AdapterName = if ($null -ne $adapter -and $null -ne $adapter.Name) { $adapter.Name } else { '' }
                            InterfaceDescription = if ($null -ne $adapter -and $null -ne $adapter.InterfaceDescription) { $adapter.InterfaceDescription } else { '' }
                            IpAddresses = if ($ipAddresses.Count -gt 0) { $ipAddresses -join ', ' } else { '' }
                            Subnets = if ($prefixes.Count -gt 0) { $prefixes -join ', ' } else { '' }
                            Gateway = if ($gatewayCandidates.Count -gt 0) { $gatewayCandidates -join ', ' } else { '' }
                            DnsServers = if ($dnsServers.Count -gt 0) { $dnsServers -join ', ' } else { '' }
                            InterfaceIndex = [int]$profile.InterfaceIndex
                            NetworkProfileName = [string]$profile.Name
                            NetworkProfileCategory = [string]$profile.NetworkCategory
                            IsDefaultSwitch = ($adapter.Name -like 'vEthernet (*Default Switch*)')
                        }
                    }
            )

            $defaultSwitchAdded = $false
            $defaultSwitchAdapters = @(Get-NetAdapter -IncludeHidden -Name 'vEthernet (Default Switch)' -ErrorAction SilentlyContinue)

            if ($defaultSwitchAdapters.Count -eq 0)
            {
                $defaultSwitchAdapters = @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'vEthernet (*Default Switch*)' })
            }

            foreach ($adapter in $defaultSwitchAdapters)
            {
                if ($null -eq $adapter -or [string]::IsNullOrWhiteSpace($adapter.Name))
                {
                    continue
                }

                if ($items | Where-Object { $_.AdapterName -ceq $adapter.Name })
                {
                    $defaultSwitchAdded = $true
                    continue
                }

                $ipConfig = Get-NetIPConfiguration -InterfaceIndex $adapter.ifIndex -Detailed -ErrorAction SilentlyContinue
                $ipv4Addresses = @($ipConfig.IPv4Address | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace($_.IPAddress) })
                $ipv6Addresses = @($ipConfig.IPv6Address | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace($_.IPAddress) -and $_.IPAddress -notlike 'fe80:*' })
                $ipAddresses = @($ipv4Addresses | ForEach-Object { $_.IPAddress }) + @($ipv6Addresses | ForEach-Object { $_.IPAddress })
                $prefixes = @($ipv4Addresses | ForEach-Object { '/' + $_.PrefixLength }) + @($ipv6Addresses | ForEach-Object { '/' + $_.PrefixLength })
                $dnsServers = @($ipConfig.DnsServer.ServerAddresses | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

                $gatewayCandidates = @()
                if ($null -ne $ipConfig.IPv4DefaultGateway -and -not [string]::IsNullOrWhiteSpace($ipConfig.IPv4DefaultGateway.NextHop)) { $gatewayCandidates += $ipConfig.IPv4DefaultGateway.NextHop }
                if ($null -ne $ipConfig.IPv6DefaultGateway -and -not [string]::IsNullOrWhiteSpace($ipConfig.IPv6DefaultGateway.NextHop)) { $gatewayCandidates += $ipConfig.IPv6DefaultGateway.NextHop }
                $gatewayCandidates = @($gatewayCandidates | Select-Object -Unique)

                $profile = Resolve-Profile $adapter.Name $adapter.ifIndex
                $items += [pscustomobject]@{
                    AdapterName = $adapter.Name
                    InterfaceDescription = if ($null -ne $adapter.InterfaceDescription) { $adapter.InterfaceDescription } else { 'Hyper-V Default Switch (ICS)' }
                    IpAddresses = if ($ipAddresses.Count -gt 0) { $ipAddresses -join ', ' } else { '' }
                    Subnets = if ($prefixes.Count -gt 0) { $prefixes -join ', ' } else { '' }
                    Gateway = if ($gatewayCandidates.Count -gt 0) { $gatewayCandidates -join ', ' } else { '' }
                    DnsServers = if ($dnsServers.Count -gt 0) { $dnsServers -join ', ' } else { '' }
                    InterfaceIndex = [int]$profile.InterfaceIndex
                    NetworkProfileName = [string]$profile.Name
                    NetworkProfileCategory = [string]$profile.NetworkCategory
                    IsDefaultSwitch = $true
                }

                $defaultSwitchAdded = $true
            }

            if (-not $defaultSwitchAdded)
            {
                $defaultSwitch = Get-VMSwitch -SwitchType Internal -ErrorAction SilentlyContinue | Where-Object { $_.Name -ceq 'Default Switch' } | Select-Object -First 1
                if ($null -ne $defaultSwitch)
                {
                    $defaultAlias = "vEthernet ($($defaultSwitch.Name))"
                    $defaultAdapter = Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -ceq $defaultAlias -or $_.Name -like 'vEthernet (*Default Switch*)' } | Select-Object -First 1

                    $ipConfig = $null
                    if ($null -ne $defaultAdapter)
                    {
                        $ipConfig = Get-NetIPConfiguration -InterfaceIndex $defaultAdapter.ifIndex -Detailed -ErrorAction SilentlyContinue
                    }

                    if ($null -eq $ipConfig)
                    {
                        $ipConfig = Get-NetIPConfiguration -InterfaceAlias $defaultAlias -Detailed -ErrorAction SilentlyContinue
                    }

                    $ipv4Addresses = @($ipConfig.IPv4Address | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace($_.IPAddress) })
                    $ipv6Addresses = @($ipConfig.IPv6Address | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace($_.IPAddress) -and $_.IPAddress -notlike 'fe80:*' })

                    if ($ipv4Addresses.Count -eq 0 -and $ipv6Addresses.Count -eq 0)
                    {
                        $fallbackIpRows = @(
                            Get-NetIPAddress -AddressFamily IPv4,IPv6 -ErrorAction SilentlyContinue |
                                Where-Object {
                                    -not [string]::IsNullOrWhiteSpace($_.IPAddress) -and
                                    $_.IPAddress -notlike 'fe80:*' -and
                                    ($_.InterfaceAlias -ceq $defaultAlias -or $_.InterfaceAlias -like '*Default Switch*')
                                }
                        )

                        $ipv4Addresses = @($fallbackIpRows | Where-Object { $_.AddressFamily -eq 'IPv4' })
                        $ipv6Addresses = @($fallbackIpRows | Where-Object { $_.AddressFamily -eq 'IPv6' })
                    }

                    $ipAddresses = @($ipv4Addresses | ForEach-Object { $_.IPAddress }) + @($ipv6Addresses | ForEach-Object { $_.IPAddress })
                    $prefixes = @($ipv4Addresses | ForEach-Object { '/' + $_.PrefixLength }) + @($ipv6Addresses | ForEach-Object { '/' + $_.PrefixLength })

                    $dnsServers = @()
                    if ($null -ne $ipConfig -and $null -ne $ipConfig.DnsServer)
                    {
                        $dnsServers = @($ipConfig.DnsServer.ServerAddresses | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
                    }

                    if ($dnsServers.Count -eq 0)
                    {
                        $dnsRows = @(
                            Get-DnsClientServerAddress -AddressFamily IPv4,IPv6 -ErrorAction SilentlyContinue |
                                Where-Object { $_.InterfaceAlias -ceq $defaultAlias -or $_.InterfaceAlias -like '*Default Switch*' }
                        )
                        $dnsServers = @($dnsRows | ForEach-Object { $_.ServerAddresses } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
                    }

                    $gatewayCandidates = @()
                    if ($null -ne $ipConfig)
                    {
                        if ($null -ne $ipConfig.IPv4DefaultGateway -and -not [string]::IsNullOrWhiteSpace($ipConfig.IPv4DefaultGateway.NextHop)) { $gatewayCandidates += $ipConfig.IPv4DefaultGateway.NextHop }
                        if ($null -ne $ipConfig.IPv6DefaultGateway -and -not [string]::IsNullOrWhiteSpace($ipConfig.IPv6DefaultGateway.NextHop)) { $gatewayCandidates += $ipConfig.IPv6DefaultGateway.NextHop }
                    }

                    if ($gatewayCandidates.Count -eq 0)
                    {
                        $routeRows = @(
                            Get-NetRoute -AddressFamily IPv4,IPv6 -ErrorAction SilentlyContinue |
                                Where-Object {
                                    ($_.InterfaceAlias -ceq $defaultAlias -or $_.InterfaceAlias -like '*Default Switch*') -and
                                    ($_.DestinationPrefix -eq '0.0.0.0/0' -or $_.DestinationPrefix -eq '::/0') -and
                                    -not [string]::IsNullOrWhiteSpace($_.NextHop) -and
                                    $_.NextHop -ne '0.0.0.0' -and
                                    $_.NextHop -ne '::'
                                }
                        )
                        $gatewayCandidates = @($routeRows | ForEach-Object { $_.NextHop })
                    }

                    $gatewayCandidates = @($gatewayCandidates | Select-Object -Unique)
                    $dnsServers = @($dnsServers | Select-Object -Unique)

                    $profile = Resolve-Profile $defaultAlias $(if ($null -ne $defaultAdapter) { $defaultAdapter.ifIndex } else { 0 })
                    $items += [pscustomobject]@{
                        AdapterName = if (-not [string]::IsNullOrWhiteSpace($defaultAlias)) { $defaultAlias } else { 'Default Switch (ICS)' }
                        InterfaceDescription = if ($null -ne $defaultAdapter -and -not [string]::IsNullOrWhiteSpace($defaultAdapter.InterfaceDescription)) { $defaultAdapter.InterfaceDescription } else { 'Hyper-V Default Switch (ICS)' }
                        IpAddresses = if ($ipAddresses.Count -gt 0) { $ipAddresses -join ', ' } else { '' }
                        Subnets = if ($prefixes.Count -gt 0) { $prefixes -join ', ' } else { '' }
                        Gateway = if ($gatewayCandidates.Count -gt 0) { $gatewayCandidates -join ', ' } else { '' }
                        DnsServers = if ($dnsServers.Count -gt 0) { $dnsServers -join ', ' } else { '' }
                        InterfaceIndex = [int]$profile.InterfaceIndex
                        NetworkProfileName = [string]$profile.Name
                        NetworkProfileCategory = [string]$profile.NetworkCategory
                        IsDefaultSwitch = $true
                    }
                }
            }

            $items | Sort-Object AdapterName -Unique | ConvertTo-Json -Depth 4 -Compress
            """;

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        return rows.Select(row => new HostNetworkAdapterInfo
        {
            AdapterName = GetString(row, "AdapterName"),
            InterfaceDescription = GetString(row, "InterfaceDescription"),
            IpAddresses = GetString(row, "IpAddresses"),
            Subnets = GetString(row, "Subnets"),
            Gateway = GetString(row, "Gateway"),
            DnsServers = GetString(row, "DnsServers"),
            InterfaceIndex = row.GetProperty("InterfaceIndex").GetInt32(),
            NetworkProfileName = GetString(row, "NetworkProfileName"),
            NetworkProfileCategory = GetString(row, "NetworkProfileCategory"),
            IsDefaultSwitch = GetBoolean(row, "IsDefaultSwitch")
        }).ToList();
    }

    public async Task<IReadOnlyList<HyperVCheckpointInfo>> GetCheckpointsAsync(string vmName, CancellationToken cancellationToken)
    {
        var script = $"$vm = Get-VM -Name {ToPsSingleQuoted(vmName)} -ErrorAction SilentlyContinue; $currentSnapshotId = ''; if ($null -ne $vm -and $null -ne $vm.ParentSnapshotId) {{ $currentSnapshotId = $vm.ParentSnapshotId.ToString() }}; @(Get-VMCheckpoint -VMName {ToPsSingleQuoted(vmName)} | ForEach-Object {{ $id = if ($null -ne $_.VMCheckpointId) {{ $_.VMCheckpointId.ToString() }} elseif ($null -ne $_.Id) {{ $_.Id.ToString() }} else {{ '' }}; $parentId = ''; if ($null -ne $_.ParentCheckpointId) {{ $parentId = $_.ParentCheckpointId.ToString() }} elseif ($null -ne $_.Parent -and $null -ne $_.Parent.VMCheckpointId) {{ $parentId = $_.Parent.VMCheckpointId.ToString() }}; $isCurrent = $false; if ($null -ne $_.IsCurrentSnapshot) {{ $isCurrent = [bool]$_.IsCurrentSnapshot }}; if (-not $isCurrent -and -not [string]::IsNullOrWhiteSpace($currentSnapshotId) -and -not [string]::IsNullOrWhiteSpace($id) -and $id -ceq $currentSnapshotId) {{ $isCurrent = $true }}; $description = ''; if ($null -ne $_.PSObject.Properties['Notes'] -and $null -ne $_.Notes) {{ $description = [string]$_.Notes }} elseif ($null -ne $_.PSObject.Properties['Description'] -and $null -ne $_.Description) {{ $description = [string]$_.Description }}; [pscustomobject]@{{ Id = $id; ParentId = $parentId; IsCurrent = $isCurrent; Name = if ($null -ne $_.Name) {{ $_.Name }} else {{ '' }}; Description = $description; CreationTime = if ($null -ne $_.CreationTime) {{ $_.CreationTime.ToString('o') }} else {{ '' }}; CheckpointType = if ($null -ne $_.CheckpointType) {{ $_.CheckpointType.ToString() }} else {{ '' }} }} }}) | ConvertTo-Json -Depth 4 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        return rows.Select(row => new HyperVCheckpointInfo
        {
            Id = GetString(row, "Id"),
            ParentId = GetString(row, "ParentId"),
            IsCurrent = GetBoolean(row, "IsCurrent"),
            Name = GetString(row, "Name"),
            Description = GetString(row, "Description"),
            Created = GetDateTime(row, "CreationTime"),
            Type = GetString(row, "CheckpointType")
        }).ToList();
    }

    public async Task CreateCheckpointAsync(string vmName, string checkpointName, string? description, CancellationToken cancellationToken)
    {
        var operationStartedUtc = DateTime.UtcNow;
        var checkpointCountBefore = await TryGetCheckpointNameCountAsync(vmName, checkpointName, cancellationToken);

        var vmNameQuoted = ToPsSingleQuoted(vmName);
        var checkpointNameQuoted = ToPsSingleQuoted(checkpointName);
        var descriptionText = string.IsNullOrWhiteSpace(description) ? string.Empty : description.Trim();
        var descriptionQuoted = ToPsSingleQuoted(descriptionText);
        var setDescriptionScript =
            "$description = " + descriptionQuoted + "; " +
            "if (-not [string]::IsNullOrWhiteSpace($description)) { " +
            "$checkpoint = Get-VMCheckpoint -VMName $vmName | Where-Object { $_.Name -ceq $checkpointName } | Sort-Object CreationTime -Descending | Select-Object -First 1; " +
            "if ($null -ne $checkpoint) { " +
            "$setVmCheckpointCmd = Get-Command -Name Set-VMCheckpoint -ErrorAction SilentlyContinue; " +
            "if ($null -ne $setVmCheckpointCmd -and $setVmCheckpointCmd.Parameters.ContainsKey('Notes')) { " +
            "Set-VMCheckpoint -VMCheckpoint $checkpoint -Notes $description -Confirm:$false -ErrorAction SilentlyContinue; " +
            "} else { " +
            "$setVmSnapshotCmd = Get-Command -Name Set-VMSnapshot -ErrorAction SilentlyContinue; " +
            "if ($null -ne $setVmSnapshotCmd -and $setVmSnapshotCmd.Parameters.ContainsKey('Notes')) { " +
            "Set-VMSnapshot -VMCheckpoint $checkpoint -Notes $description -Confirm:$false -ErrorAction SilentlyContinue; " +
            "} " +
            "} " +
            "} " +
            "}";

        try
        {
            try
            {
                await InvokeNonQueryAsync(
                    "$vmName = " + vmNameQuoted + "; " +
                    "$checkpointName = " + checkpointNameQuoted + "; " +
                    "Checkpoint-VM -VMName $vmName -SnapshotName $checkpointName -Confirm:$false; " +
                    setDescriptionScript,
                    cancellationToken);
            }
            catch (InvalidOperationException ex) when (IsProductionCheckpointError(ex.Message))
            {
                Log.Warning(ex,
                    "Production checkpoint creation failed for VM {VmName}. Retrying once with temporary Standard checkpoint type.",
                    vmName);

                var fallbackScript = $"$vmName = {vmNameQuoted}; " +
                                     $"$checkpointName = {checkpointNameQuoted}; " +
                                     "$vm = Get-VM -Name $vmName; " +
                                     "$originalType = $vm.CheckpointType; " +
                                     "try { " +
                                     "Set-VM -Name $vmName -CheckpointType Standard; " +
                                     "Checkpoint-VM -VMName $vmName -SnapshotName $checkpointName -Confirm:$false; " +
                                     setDescriptionScript +
                                     "} finally { " +
                                     "if ($null -ne $originalType) { Set-VM -Name $vmName -CheckpointType $originalType } " +
                                     "}";

                await InvokeNonQueryAsync(fallbackScript, cancellationToken);
            }
        }
        catch (InvalidOperationException ex)
        {
            if (await WasCheckpointCreatedDespiteErrorAsync(vmName, checkpointName, operationStartedUtc, checkpointCountBefore, cancellationToken))
            {
                Log.Warning(ex,
                    "Checkpoint create command reported an error but checkpoint exists. Treating as success. VmName={VmName}; CheckpointName={CheckpointName}",
                    vmName,
                    checkpointName);
                return;
            }

            throw;
        }
    }

    private async Task<int?> TryGetCheckpointNameCountAsync(string vmName, string checkpointName, CancellationToken cancellationToken)
    {
        try
        {
            var checkpoints = await GetCheckpointsAsync(vmName, cancellationToken);
            return checkpoints.Count(item => string.Equals(item.Name, checkpointName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private async Task<bool> WasCheckpointCreatedDespiteErrorAsync(
        string vmName,
        string checkpointName,
        DateTime operationStartedUtc,
        int? checkpointCountBefore,
        CancellationToken cancellationToken)
    {
        try
        {
            var checkpoints = await GetCheckpointsAsync(vmName, cancellationToken);
            var matching = checkpoints
                .Where(item => string.Equals(item.Name, checkpointName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matching.Count == 0)
            {
                return false;
            }

            if (checkpointCountBefore.HasValue && matching.Count > checkpointCountBefore.Value)
            {
                return true;
            }

            // Fallback when baseline count was unavailable or unchanged: accept entries
            // created around operation start to avoid false error notifications.
            return matching.Any(item => item.Created != DateTime.MinValue
                                        && item.Created >= operationStartedUtc.AddMinutes(-1));
        }
        catch
        {
            return false;
        }
    }

    public Task ApplyCheckpointAsync(string vmName, string checkpointName, string? checkpointId, CancellationToken cancellationToken)
    {
        var script = $"$vmName = {ToPsSingleQuoted(vmName)}; " +
                     $"$checkpointName = {ToPsSingleQuoted(checkpointName)}; " +
                     $"$checkpointId = {ToPsSingleQuoted(checkpointId ?? string.Empty)}; " +
                     "$checkpoint = $null; " +
                     "if (-not [string]::IsNullOrWhiteSpace($checkpointId)) { $checkpoint = Get-VMCheckpoint -VMName $vmName | ForEach-Object { $currentId = ''; if ($null -ne $_.VMCheckpointId) { $currentId = $_.VMCheckpointId.ToString() } elseif ($null -ne $_.Id) { $currentId = $_.Id.ToString() }; if ($currentId -ceq $checkpointId) { $_ } } | Select-Object -First 1 }; " +
                     "if ($null -eq $checkpoint) { $checkpoint = Get-VMCheckpoint -VMName $vmName | Where-Object { $_.Name -ceq $checkpointName } | Select-Object -First 1 }; " +
                     "if ($null -eq $checkpoint) { throw \"Checkpoint '$checkpointName' wurde auf VM '$vmName' nicht gefunden.\" }; " +
                     "Restore-VMCheckpoint -VMCheckpoint $checkpoint -Confirm:$false";

        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public Task RemoveCheckpointAsync(string vmName, string checkpointName, string? checkpointId, CancellationToken cancellationToken)
    {
        var script = $"$vmName = {ToPsSingleQuoted(vmName)}; " +
                     $"$checkpointName = {ToPsSingleQuoted(checkpointName)}; " +
                     $"$checkpointId = {ToPsSingleQuoted(checkpointId ?? string.Empty)}; " +
                     "$checkpoint = $null; " +
                     "if (-not [string]::IsNullOrWhiteSpace($checkpointId)) { $checkpoint = Get-VMCheckpoint -VMName $vmName | ForEach-Object { $currentId = ''; if ($null -ne $_.VMCheckpointId) { $currentId = $_.VMCheckpointId.ToString() } elseif ($null -ne $_.Id) { $currentId = $_.Id.ToString() }; if ($currentId -ceq $checkpointId) { $_ } } | Select-Object -First 1 }; " +
                     "if ($null -eq $checkpoint) { $checkpoint = Get-VMCheckpoint -VMName $vmName | Where-Object { $_.Name -ceq $checkpointName } | Select-Object -First 1 }; " +
                     "if ($null -eq $checkpoint) { throw \"Checkpoint '$checkpointName' wurde auf VM '$vmName' nicht gefunden.\" }; " +
                     "Remove-VMCheckpoint -VMCheckpoint $checkpoint -Confirm:$false";

        return InvokeNonQueryAsync(script, cancellationToken);
    }

    public static string RecommendedConsoleHost()
    {
        var machine = Environment.MachineName;
        try
        {
            var suffix = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName?.Trim().Trim('.');
            if (!string.IsNullOrEmpty(suffix)) return $"{machine}.{suffix}";
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }
        return machine;
    }

    internal static string ConsoleTarget(string? computerName)
    {
        var name = computerName?.Trim() ?? "";
        var host = name.TrimEnd('.');
        return host is "" or "127.0.0.1" or "::1" or "[::1]" ||
               host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? RecommendedConsoleHost()
            : name;
    }

    // Only close a console launched for this exact host and VM by this HyperTool instance.
    private readonly Dictionary<(string Host, string Vm), Process> _consoles = new();

    public async Task OpenVmConnectAsync(string vmName, string computerName, bool openWithSessionEdit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        computerName = ConsoleTarget(computerName);
        var processStartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "vmconnect.exe"))
        {
            UseShellExecute = true
        };

        processStartInfo.ArgumentList.Add(computerName);
        processStartInfo.ArgumentList.Add(vmName);

        if (openWithSessionEdit)
        {
            processStartInfo.ArgumentList.Add("/edit");
        }

        try
        {
            var process = await Task.Run(() =>
            {
                WindowsSessionEnd.CheckCommandStart(cancellationToken);
                return Process.Start(processStartInfo);
            }, cancellationToken).ConfigureAwait(false);
            if (process is not null)
            {
                lock (_consoles)
                {
                    if (_consoles.Remove((computerName, vmName), out var old)) old.Dispose();
                    _consoles[(computerName, vmName)] = process;
                }
            }
            Log.Information("vmconnect started for VM {VmName} on host {ComputerName} (SessionEdit: {SessionEdit})", vmName, computerName, openWithSessionEdit);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to start vmconnect for VM {VmName}", vmName);
            throw;
        }
    }

    public async Task ReopenVmConnectWithSessionEditAsync(string vmName, string computerName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var host = ConsoleTarget(computerName);
        Process? previous;
        lock (_consoles) _consoles.Remove((host, vmName), out previous);
        using (previous)
        {
            if (previous is not null && !previous.HasExited)
            {
                if (!previous.CloseMainWindow())
                    throw new InvalidOperationException("Bitte die VMConnect-Konsole dieser VM manuell schließen.");
                await previous.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(4), cancellationToken);
            }
        }
        await OpenVmConnectAsync(vmName, host, openWithSessionEdit: true, cancellationToken);
    }

    public async Task<(bool HasEnoughSpace, long RequiredBytes, long AvailableBytes, string TargetDrive)> CheckExportDiskSpaceAsync(
        string vmName,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var script =
            $"$vmName = {ToPsSingleQuoted(vmName)}; " +
            $"$destinationPath = {ToPsSingleQuoted(destinationPath)}; " +
            "$required = 0; " +
            "$measure = Measure-VM -VMName $vmName -ErrorAction SilentlyContinue; " +
            "if ($null -ne $measure -and $null -ne $measure.TotalDiskAllocation) { $required = [int64]$measure.TotalDiskAllocation }; " +
            "if ($required -le 0) { " +
            "$diskBytes = @(Get-VMHardDiskDrive -VMName $vmName -ErrorAction SilentlyContinue | ForEach-Object { if ($null -ne $_.Path -and (Test-Path -LiteralPath $_.Path -PathType Leaf)) { (Get-Item -LiteralPath $_.Path).Length } else { 0 } }); " +
            "$required = [int64](($diskBytes | Measure-Object -Sum).Sum) " +
            "}; " +
            "if ($required -le 0) { $required = 1 }; " +
            "$available = -1; " +
            "$targetDrive = ''; " +
            "$uncRoot = $null; " +
            "if ($destinationPath -match '^(\\\\[^\\\\]+\\\\[^\\\\]+)') { $uncRoot = $Matches[1]; $targetDrive = $uncRoot }; " +
            "if ([string]::IsNullOrWhiteSpace($targetDrive)) { $targetDrive = [System.IO.Path]::GetPathRoot($destinationPath) }; " +
            "if ([string]::IsNullOrWhiteSpace($targetDrive)) { $targetDrive = [System.IO.Path]::GetPathRoot((Get-Location).Path) }; " +
            "if (-not [string]::IsNullOrWhiteSpace($uncRoot)) { " +
            "$tempDriveName = 'HT' + [System.Guid]::NewGuid().ToString('N').Substring(0, 8); " +
            "try { " +
            "$uncDrive = New-PSDrive -Name $tempDriveName -PSProvider FileSystem -Root $uncRoot -ErrorAction Stop; " +
            "if ($null -ne $uncDrive -and $null -ne $uncDrive.Free) { $available = [int64]$uncDrive.Free } " +
            "} catch { $available = -1 } " +
            "finally { Remove-PSDrive -Name $tempDriveName -Force -ErrorAction SilentlyContinue } " +
            "} else { " +
            "if (-not [string]::IsNullOrWhiteSpace($targetDrive)) { " +
            "try { $available = [int64](New-Object System.IO.DriveInfo($targetDrive)).AvailableFreeSpace } catch { $available = -1 } " +
            "} " +
            "}; " +
            "$hasEnoughSpace = if ($available -ge 0) { $available -ge $required } else { $true }; " +
            "[pscustomobject]@{ HasEnoughSpace = $hasEnoughSpace; RequiredBytes = $required; AvailableBytes = $available; TargetDrive = $targetDrive } | ConvertTo-Json -Depth 3 -Compress";

        var rows = await InvokeJsonArrayAsync(script, cancellationToken);
        var row = rows.FirstOrDefault();
        if (row.ValueKind == JsonValueKind.Undefined)
        {
            return (false, 0, 0, string.Empty);
        }

        return (
            HasEnoughSpace: GetBoolean(row, "HasEnoughSpace"),
            RequiredBytes: GetInt64(row, "RequiredBytes"),
            AvailableBytes: GetInt64(row, "AvailableBytes"),
            TargetDrive: GetString(row, "TargetDrive"));
    }

    public async Task ExportVmAsync(string vmName, string destinationPath, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var script =
            $"$vmName = {ToPsSingleQuoted(vmName)}; " +
            $"$destinationPath = {ToPsSingleQuoted(destinationPath)}; " +
            "$job = Export-VM -Name $vmName -Path $destinationPath -Confirm:$false -AsJob; " +
            "if ($null -eq $job) { throw 'Export-Job konnte nicht gestartet werden.' }; " +
            "$lastProgress = -1; " +
            "while ($true) { " +
            "$job = Get-Job -Id $job.Id -ErrorAction SilentlyContinue; " +
            "if ($null -eq $job) { break }; " +
            "if ($job.State -ne 'Running' -and $job.State -ne 'NotStarted') { break }; " +
            "$percent = $null; " +
            "if ($job.ChildJobs.Count -gt 0) { " +
            "$childJob = $job.ChildJobs[0]; " +
            "$progressRecord = $childJob.Progress | Select-Object -Last 1; " +
            "if ($null -ne $progressRecord -and $null -ne $progressRecord.PercentComplete) { $percent = [int]$progressRecord.PercentComplete }; " +
            "if ($null -eq $percent -and $null -ne $childJob.PercentComplete) { $percent = [int]$childJob.PercentComplete }; " +
            "if ($null -eq $percent -and $null -ne $childJob.StatusMessage -and $childJob.StatusMessage -match '(?<p>\\d{1,3})\\s*%') { $percent = [int]$Matches['p'] } " +
            "}; " +
            "if ($null -eq $percent) { Start-Sleep -Milliseconds 500; continue }; " +
            "if ($lastProgress -ge 0 -and $percent -lt $lastProgress) { $percent = $lastProgress }; " +
            "if ($percent -gt 99) { $percent = 99 }; " +
            "if ($percent -ne $lastProgress) { Write-Output ('HT_PROGRESS:' + $percent); $lastProgress = $percent }; " +
            "Start-Sleep -Milliseconds 500 " +
            "}; " +
            "Wait-Job -Id $job.Id | Out-Null; " +
            "$job = Get-Job -Id $job.Id; " +
            "if ($job.State -ne 'Completed') { " +
            "$reason = ($job.ChildJobs | ForEach-Object { if ($null -ne $_.JobStateInfo -and $null -ne $_.JobStateInfo.Reason) { $_.JobStateInfo.Reason.Message } }) -join '; '; " +
            "if ([string]::IsNullOrWhiteSpace($reason)) { $reason = (Receive-Job -Id $job.Id -Keep 2>&1 | Out-String) }; " +
            "Remove-Job -Id $job.Id -Force -ErrorAction SilentlyContinue; " +
            "throw $reason " +
            "}; " +
            "Receive-Job -Id $job.Id -Keep | Out-Null; " +
            "Write-Output 'HT_PROGRESS:100'; " +
            "Remove-Job -Id $job.Id -Force -ErrorAction SilentlyContinue";

        progress?.Report(0);
        _ = await InvokePowerShellWithProgressAsync(script, progress, cancellationToken);
        progress?.Report(100);
    }

    public async Task<ImportVmResult> ImportVmAsync(
        string importPath,
        string destinationPath,
        string? requestedVmName,
        string? requestedFolderName,
        string importMode,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var script = $"$importPath = {ToPsSingleQuoted(importPath)}; " +
                     $"$destinationPath = {ToPsSingleQuoted(destinationPath)}; " +
                     $"$requestedVmName = {ToPsSingleQuoted(requestedVmName ?? string.Empty)}; " +
                     $"$requestedFolderName = {ToPsSingleQuoted(requestedFolderName ?? string.Empty)}; " +
                     $"$importMode = {ToPsSingleQuoted(importMode ?? string.Empty)}.ToLowerInvariant(); " +
                     "if (-not (Test-Path -LiteralPath $importPath)) { throw \"Import-Pfad nicht gefunden: $importPath\" }; " +
                     "if (@('copy','register','restore') -notcontains $importMode) { $importMode = 'copy' }; " +
                     "if ($importMode -eq 'copy' -and [string]::IsNullOrWhiteSpace($destinationPath)) { throw \"Zielpfad für den Import fehlt.\" }; " +
                     "if ($importMode -eq 'copy' -and -not (Test-Path -LiteralPath $destinationPath -PathType Container)) { New-Item -Path $destinationPath -ItemType Directory -Force | Out-Null }; " +
                     "$existingVms = @(Get-VM -ErrorAction SilentlyContinue); " +
                     "$existingVmNames = @($existingVms | Select-Object -ExpandProperty Name); " +
                     "$existingVmIds = @($existingVms | Select-Object -ExpandProperty Id); " +
                     "function Get-UniqueVmName([string]$baseName, [string[]]$reservedNames) { " +
                     "if ([string]::IsNullOrWhiteSpace($baseName)) { $baseName = 'Imported-VM' }; " +
                     "$candidate = $baseName; $index = 1; " +
                     "while ($reservedNames | Where-Object { $_ -ceq $candidate }) { $candidate = $baseName + '-' + $index; $index++ }; " +
                     "return $candidate }; " +
                     "function Normalize-FolderName([string]$value) { " +
                     "$name = if ([string]::IsNullOrWhiteSpace($value)) { '' } else { $value.Trim() }; " +
                     "if ([string]::IsNullOrWhiteSpace($name)) { return '' }; " +
                     "$name = [regex]::Replace($name, '[<>:/\\|?*]', '_'); " +
                     "$name = $name.Trim('. ').Trim(); " +
                     "if ([string]::IsNullOrWhiteSpace($name)) { return '' }; return $name }; " +
                     "function Get-UniqueFolderPath([string]$rootPath, [string]$baseName) { " +
                     "$cleanBase = Normalize-FolderName $baseName; if ([string]::IsNullOrWhiteSpace($cleanBase)) { $cleanBase = 'Imported-VM' }; " +
                     "$candidate = Join-Path $rootPath $cleanBase; $index = 1; " +
                     "while (Test-Path -LiteralPath $candidate -PathType Container) { $candidate = Join-Path $rootPath ($cleanBase + '-' + $index); $index++ }; " +
                     "return $candidate }; " +
                     "$destinationRoot = $destinationPath; " +
                     "if ([System.IO.Path]::GetFullPath($importPath).TrimEnd('\\') -eq [System.IO.Path]::GetFullPath($destinationRoot).TrimEnd('\\')) { $destinationRoot = Join-Path $destinationRoot ('Imported-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }; " +
                     "$vmStoragePath = ''; " +
                     "$configPath = $importPath; " +
                     "if (Test-Path -LiteralPath $importPath -PathType Container) { " +
                     "$configFile = Get-ChildItem -LiteralPath $importPath -Recurse -File | Where-Object { $_.Extension -in '.vmcx', '.xml' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1; " +
                     "if ($null -eq $configFile) { throw \"Keine VM-Konfigurationsdatei (.vmcx/.xml) im Ordner gefunden.\" }; " +
                     "$configPath = $configFile.FullName; }; " +
                     "$switchFallbackMode = 'none'; " +
                     "$switchFallbackAdjustedAdapters = 0; " +
                     "if ($importMode -eq 'copy') { " +
                     "$baseFolderName = if (-not [string]::IsNullOrWhiteSpace($requestedFolderName)) { $requestedFolderName } elseif (-not [string]::IsNullOrWhiteSpace($requestedVmName)) { $requestedVmName } else { [System.IO.Path]::GetFileNameWithoutExtension($configPath) }; " +
                     "$vmStoragePath = Get-UniqueFolderPath $destinationRoot $baseFolderName; " +
                     "$virtualMachinePath = Join-Path $vmStoragePath 'Virtual Machines'; " +
                     "$snapshotPath = Join-Path $vmStoragePath 'Snapshots'; " +
                     "$vhdPath = Join-Path $vmStoragePath 'Virtual Disks'; " +
                     "$smartPagingPath = Join-Path $vmStoragePath 'Smart Paging'; " +
                     "foreach ($path in @($vmStoragePath, $virtualMachinePath, $snapshotPath, $vhdPath, $smartPagingPath)) { if (-not (Test-Path -LiteralPath $path -PathType Container)) { New-Item -Path $path -ItemType Directory -Force | Out-Null } }; " +
                     "$compareReport = Compare-VM -Path $configPath -Copy -GenerateNewId -VirtualMachinePath $virtualMachinePath -VhdDestinationPath $vhdPath -SnapshotFilePath $snapshotPath -SmartPagingFilePath $smartPagingPath -ErrorAction Stop; " +
                     "} elseif ($importMode -eq 'register') { " +
                     "$compareReport = Compare-VM -Path $configPath -Register -ErrorAction Stop; " +
                     "} else { " +
                     "$compareReport = Compare-VM -Path $configPath -ErrorAction Stop; " +
                     "}; " +
                     "if ($null -eq $compareReport) { throw 'Kompatibilitätsprüfung für VM-Import fehlgeschlagen.' }; " +
                     "$defaultSwitch = Get-VMSwitch -ErrorAction SilentlyContinue | Where-Object { $_.Name -ceq 'Default Switch' } | Select-Object -First 1; " +
                     "$adapterSources = @(); " +
                     "if ($null -ne $compareReport.Incompatibilities) { " +
                     "$adapterSources = @($compareReport.Incompatibilities | ForEach-Object { if ($null -ne $_.Source -and $_.Source.PSObject.TypeNames -contains 'Microsoft.HyperV.PowerShell.VMNetworkAdapter') { $_.Source } }) " +
                     "}; " +
                     "$adapterSources = @($adapterSources | Sort-Object Id -Unique); " +
                     "foreach ($adapter in $adapterSources) { " +
                     "if ($null -eq $adapter) { continue }; " +
                     "try { " +
                     "if ($null -ne $defaultSwitch -and -not [string]::IsNullOrWhiteSpace($defaultSwitch.Name)) { " +
                     "Connect-VMNetworkAdapter -VMNetworkAdapter $adapter -SwitchName $defaultSwitch.Name -ErrorAction Stop; " +
                     "$switchFallbackMode = 'default'; " +
                     "} else { " +
                     "Disconnect-VMNetworkAdapter -VMNetworkAdapter $adapter -ErrorAction Stop; " +
                     "if ($switchFallbackMode -ne 'default') { $switchFallbackMode = 'disconnected' }; " +
                     "}; " +
                     "$switchFallbackAdjustedAdapters++; " +
                     "} catch { " +
                     "if ($switchFallbackMode -eq 'none') { $switchFallbackMode = 'unresolved' }; " +
                     "} " +
                     "}; " +
                     "$job = Import-VM -CompatibilityReport $compareReport -Confirm:$false -AsJob; " +
                     "if ($null -eq $job) { throw 'Import-Job konnte nicht gestartet werden.' }; " +
                     "$lastProgress = -1; " +
                     "while ($true) { " +
                     "$job = Get-Job -Id $job.Id -ErrorAction SilentlyContinue; if ($null -eq $job) { break }; " +
                     "if ($job.State -ne 'Running' -and $job.State -ne 'NotStarted') { break }; " +
                     "$percent = $null; " +
                     "if ($job.ChildJobs.Count -gt 0) { $progressRecord = $job.ChildJobs[0].Progress | Select-Object -Last 1; if ($null -ne $progressRecord -and $null -ne $progressRecord.PercentComplete) { $percent = [int]$progressRecord.PercentComplete } }; " +
                     "if ($null -eq $percent) { Start-Sleep -Milliseconds 500; continue }; " +
                     "if ($percent -gt 99) { $percent = 99 }; " +
                     "if ($percent -ne $lastProgress) { Write-Output ('HT_PROGRESS:' + $percent); $lastProgress = $percent }; " +
                     "Start-Sleep -Milliseconds 500 }; " +
                     "Wait-Job -Id $job.Id | Out-Null; $job = Get-Job -Id $job.Id; " +
                     "if ($job.State -ne 'Completed') { " +
                     "$reason = ($job.ChildJobs | ForEach-Object { if ($null -ne $_.JobStateInfo -and $null -ne $_.JobStateInfo.Reason) { $_.JobStateInfo.Reason.Message } }) -join '; '; " +
                     "if ([string]::IsNullOrWhiteSpace($reason)) { $reason = (Receive-Job -Id $job.Id -Keep 2>&1 | Out-String) }; " +
                     "Remove-Job -Id $job.Id -Force -ErrorAction SilentlyContinue; throw $reason }; " +
                     "$jobOutput = @(Receive-Job -Id $job.Id -Keep 2>&1); " +
                     "$importedVm = $jobOutput | Where-Object { $_ -is [Microsoft.HyperV.PowerShell.VirtualMachine] } | Select-Object -First 1; " +
                     "if ($null -eq $importedVm) { $newVmCandidates = @(Get-VM -ErrorAction SilentlyContinue | Where-Object { $existingVmIds -notcontains $_.Id }); if ($newVmCandidates.Count -gt 0) { $importedVm = $newVmCandidates | Select-Object -First 1 } }; " +
                     "Remove-Job -Id $job.Id -Force -ErrorAction SilentlyContinue; " +
                     "if ($null -eq $importedVm) { throw \"Import-VM hat keine VM zurückgegeben.\" }; " +
                     "$importedName = if ($null -ne $importedVm.Name) { $importedVm.Name } else { '' }; " +
                     "$renamed = $false; $originalName = $importedName; " +
                     "if (-not [string]::IsNullOrWhiteSpace($requestedVmName)) { " +
                     "$targetName = Get-UniqueVmName $requestedVmName @($existingVmNames + $importedName); " +
                     "if (-not [string]::IsNullOrWhiteSpace($targetName) -and $targetName -cne $importedName) { Rename-VM -VM $importedVm -NewName $targetName -Confirm:$false -ErrorAction Stop; $importedName = $targetName; $renamed = $true } " +
                     "} elseif (-not [string]::IsNullOrWhiteSpace($importedName) -and ($existingVmNames | Where-Object { $_ -ceq $importedName })) { " +
                     "$targetName = Get-UniqueVmName ($importedName + '-import') @($existingVmNames + $importedName); " +
                     "Rename-VM -VM $importedVm -NewName $targetName -Confirm:$false -ErrorAction Stop; $importedName = $targetName; $renamed = $true }; " +
                     "Write-Output 'HT_PROGRESS:100'; " +
                     "Write-Output ('HT_RESULT:' + $importedName); " +
                     "Write-Output ('HT_ORIGINAL:' + $originalName); " +
                     "Write-Output ('HT_RENAMED:' + $renamed); " +
                     "Write-Output ('HT_DESTINATION:' + $vmStoragePath); " +
                     "Write-Output ('HT_MODE:' + $importMode); " +
                     "Write-Output ('HT_SWITCH_MODE:' + $switchFallbackMode); " +
                     "Write-Output ('HT_SWITCH_ADJUSTED:' + $switchFallbackAdjustedAdapters)";

        progress?.Report(0);
        var output = await InvokePowerShellWithProgressAsync(script, progress, cancellationToken);
        progress?.Report(100);

        static string? GetResultToken(string source, string prefix)
        {
            return source
                .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .LastOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal));
        }

        var importedName = GetResultToken(output, "HT_RESULT:");
        var originalName = GetResultToken(output, "HT_ORIGINAL:");
        var renamedFlag = GetResultToken(output, "HT_RENAMED:");
        var destinationFolder = GetResultToken(output, "HT_DESTINATION:");
        var importModeResult = GetResultToken(output, "HT_MODE:");
        var switchModeResult = GetResultToken(output, "HT_SWITCH_MODE:");
        var switchAdjustedResult = GetResultToken(output, "HT_SWITCH_ADJUSTED:");

        if (string.IsNullOrWhiteSpace(importedName))
        {
            throw new InvalidOperationException("Import-VM hat keinen VM-Namen zurückgegeben.");
        }

        var resolvedImportedName = importedName["HT_RESULT:".Length..].Trim();
        var resolvedOriginalName = string.IsNullOrWhiteSpace(originalName)
            ? resolvedImportedName
            : originalName["HT_ORIGINAL:".Length..].Trim();
        var renamedDueToConflict = !string.IsNullOrWhiteSpace(renamedFlag)
            && bool.TryParse(renamedFlag["HT_RENAMED:".Length..].Trim(), out var parsedRenamed)
            && parsedRenamed;

        return new ImportVmResult
        {
            VmName = resolvedImportedName,
            OriginalName = resolvedOriginalName,
            RenamedDueToConflict = renamedDueToConflict,
            DestinationFolderPath = string.IsNullOrWhiteSpace(destinationFolder) ? string.Empty : destinationFolder["HT_DESTINATION:".Length..].Trim(),
            ImportMode = string.IsNullOrWhiteSpace(importModeResult) ? string.Empty : importModeResult["HT_MODE:".Length..].Trim(),
            SwitchFallbackMode = string.IsNullOrWhiteSpace(switchModeResult) ? string.Empty : switchModeResult["HT_SWITCH_MODE:".Length..].Trim(),
            SwitchFallbackAdjustedAdapters = string.IsNullOrWhiteSpace(switchAdjustedResult)
                ? 0
                : int.TryParse(switchAdjustedResult["HT_SWITCH_ADJUSTED:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedAdjusted)
                    ? Math.Max(parsedAdjusted, 0)
                    : 0
        };
    }

    private async Task InvokeNonQueryAsync(string script, CancellationToken cancellationToken)
    {
        _ = await InvokePowerShellAsync(script, cancellationToken);
    }

    private static async Task<IReadOnlyList<JsonElement>> InvokeJsonArrayAsync(string script, CancellationToken cancellationToken)
    {
        var json = await InvokePowerShellAsync(script, cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return document.RootElement.EnumerateArray().Select(element => element.Clone()).ToList();
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return [document.RootElement.Clone()];
        }

        return [];
    }

    private static async Task<string> InvokePowerShellAsync(string script, CancellationToken cancellationToken, bool requireHyperVModule = true)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, WindowsSessionEnd.EndingToken);
        cancellationToken = lifetime.Token;
        var wrappedScript = "$ErrorActionPreference = 'Stop'; " +
                            "[Console]::InputEncoding = [System.Text.Encoding]::UTF8; " +
                            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
                            "$OutputEncoding = [System.Text.Encoding]::UTF8; " +
                            (requireHyperVModule ? "Import-Module Hyper-V -ErrorAction Stop; " : "") + script;
        var processStartInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        processStartInfo.ArgumentList.Add("-NoProfile");
        processStartInfo.ArgumentList.Add("-NonInteractive");
        processStartInfo.ArgumentList.Add("-Command");
        processStartInfo.ArgumentList.Add(wrappedScript);
        processStartInfo.StandardOutputEncoding = Encoding.UTF8;
        processStartInfo.StandardErrorEncoding = Encoding.UTF8;

        WindowsSessionEnd.CheckCommandStart(cancellationToken);
        using var process = Process.Start(processStartInfo);
        if (process is null)
        {
            throw new InvalidOperationException("PowerShell konnte nicht gestartet werden.");
        }

        var standardOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardErrorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }

            throw;
        }

        var standardOutput = await standardOutputTask;
        var standardError = await standardErrorTask;

        if (process.ExitCode != 0)
        {
            var message = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardError;

            if (IsHyperVPermissionError(message))
            {
                var elevatedHint = IsProcessElevated()
                    ? " Der Prozess läuft bereits erhöht. Prüfe Importpfad, Dateizugriffe und Hyper-V-Konfiguration."
                    : " Bitte HyperTool als Administrator starten oder den Benutzer zur Gruppe 'Hyper-V-Administratoren' hinzufügen.";
                throw new UnauthorizedAccessException(
                    "Keine Berechtigung für Hyper-V." + elevatedHint);
            }

            throw new InvalidOperationException($"Hyper-V PowerShell command failed:{Environment.NewLine}{message.Trim()}");
        }

        return standardOutput.Trim();
    }

    private static async Task InvokePowerShellElevatedNonQueryAsync(string script, CancellationToken cancellationToken)
    {
        // No writable temporary script or result file crosses the UAC boundary.
        var command = """
            $ErrorActionPreference = 'Stop'
            try {
            """ + "\n" + script + "\n" + """
                exit 0
            } catch {
                if ($_.Exception.Message -match 'Group Policy|Gruppenrichtlinie|Network List Manager Policies') { exit 4 }
                if ($_.CategoryInfo.Category -eq 'PermissionDenied') { exit 3 }
                exit 8
            }
            """;
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            WorkingDirectory = Environment.SystemDirectory,
            Arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(command)),
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        };
        try
        {
            using var process = await Task.Run(() => { WindowsSessionEnd.CheckCommandStart(cancellationToken); return Process.Start(start); }, cancellationToken)
                ?? throw new InvalidOperationException("Windows PowerShell konnte nicht gestartet werden.");
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0)
                throw new InvalidOperationException(process.ExitCode switch
                {
                    3 => "Windows hat den Zugriff verweigert. Administratorrechte prüfen.",
                    4 => "Eine Gruppenrichtlinie verhindert die Änderung.",
                    5 => "Das Netzwerk hat sich geändert oder ist nicht eindeutig. Bitte die Adapter aktualisieren.",
                    6 => "Ein Domänenprofil kann nicht manuell geändert werden.",
                    7 => "Windows hat das neue Netzprofil nicht bestätigt. Bitte die Adapter aktualisieren.",
                    _ => $"Windows konnte die Änderung nicht ausführen (PowerShell-Code {process.ExitCode})."
                });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new UnauthorizedAccessException("Die Administratoranfrage wurde abgebrochen.", ex);
        }
    }

    private static async Task<string> InvokePowerShellWithProgressAsync(string script, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, WindowsSessionEnd.EndingToken);
        cancellationToken = lifetime.Token;
        var wrappedScript = "$ErrorActionPreference = 'Stop'; " +
                            "[Console]::InputEncoding = [System.Text.Encoding]::UTF8; " +
                            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
                            "$OutputEncoding = [System.Text.Encoding]::UTF8; " +
                            $"Import-Module Hyper-V -ErrorAction Stop; {script}";

        var processStartInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        processStartInfo.ArgumentList.Add("-NoProfile");
        processStartInfo.ArgumentList.Add("-NonInteractive");
        processStartInfo.ArgumentList.Add("-Command");
        processStartInfo.ArgumentList.Add(wrappedScript);
        processStartInfo.StandardOutputEncoding = Encoding.UTF8;
        processStartInfo.StandardErrorEncoding = Encoding.UTF8;

        WindowsSessionEnd.CheckCommandStart(cancellationToken);
        using var process = Process.Start(processStartInfo);
        if (process is null)
        {
            throw new InvalidOperationException("PowerShell konnte nicht gestartet werden.");
        }

        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();

        process.OutputDataReceived += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Data))
            {
                return;
            }

            if (TryParseProgressLine(args.Data, out var percent))
            {
                progress?.Report(percent);
                return;
            }

            outputBuilder.AppendLine(args.Data);
        };

        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                errorBuilder.AppendLine(args.Data);
            }
        };

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            var message = errorBuilder.Length == 0 ? outputBuilder.ToString() : errorBuilder.ToString();

            if (IsHyperVPermissionError(message))
            {
                var elevatedHint = IsProcessElevated()
                    ? " Der Prozess läuft bereits erhöht. Prüfe Importpfad, Dateizugriffe und Hyper-V-Konfiguration."
                    : " Bitte HyperTool als Administrator starten oder den Benutzer zur Gruppe 'Hyper-V-Administratoren' hinzufügen.";
                throw new UnauthorizedAccessException(
                    "Keine Berechtigung für Hyper-V." + elevatedHint);
            }

            throw new InvalidOperationException($"Hyper-V PowerShell command failed:{Environment.NewLine}{message.Trim()}");
        }

        return outputBuilder.ToString().Trim();
    }

    private static string ToPsSingleQuoted(string value)
    {
        var escaped = (value ?? string.Empty).Replace("'", "''", StringComparison.Ordinal);
        return $"'{escaped}'";
    }

    private static string GetString(JsonElement source, string propertyName)
    {
        if (!source.TryGetProperty(propertyName, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Null => string.Empty,
            _ => value.ToString()
        };
    }

    private static DateTime GetDateTime(JsonElement source, string propertyName)
    {
        if (!source.TryGetProperty(propertyName, out var value))
        {
            return DateTime.MinValue;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String when DateTime.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) => parsed,
            _ => DateTime.MinValue
        };
    }

    private static long GetInt64(JsonElement source, string propertyName)
    {
        if (!source.TryGetProperty(propertyName, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var parsed) => parsed,
            JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    private static bool GetBoolean(JsonElement source, string propertyName)
    {
        if (!source.TryGetProperty(propertyName, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => false
        };
    }

    private static double GetDouble(JsonElement source, string propertyName)
    {
        if (!source.TryGetProperty(propertyName, out var value))
        {
            return 0d;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var parsed) => parsed,
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0d
        };
    }

    private static bool TryParseProgressLine(string line, out int percent)
    {
        percent = 0;
        const string prefix = "HT_PROGRESS:";
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var value = line[prefix.Length..].Trim();
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        percent = Math.Clamp(parsed, 0, 100);
        return true;
    }

    private static bool IsProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsHyperVPermissionError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        return message.Contains("erforderliche Berechtigung", StringComparison.OrdinalIgnoreCase)
               || message.Contains("authorization policy", StringComparison.OrdinalIgnoreCase)
               || message.Contains("required permission", StringComparison.OrdinalIgnoreCase)
               || message.Contains("access is denied", StringComparison.OrdinalIgnoreCase)
               || message.Contains("virtualizationexception", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> GetStringList(JsonElement row, string propertyName)
    {
        if (!row.TryGetProperty(propertyName, out var element))
        {
            return [];
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => (item.GetString() ?? string.Empty).Trim())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var value = element.ToString().Trim();
        return string.IsNullOrWhiteSpace(value) ? [] : [value];
    }

    private static bool IsProductionCheckpointError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        return message.Contains("production checkpoint", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Produktionsprüfpunkt", StringComparison.OrdinalIgnoreCase)
               || message.Contains("VSS", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Die Erstellung eines Prüfpunkts ist fehlgeschlagen", StringComparison.OrdinalIgnoreCase)
               || message.Contains("failed to create checkpoint", StringComparison.OrdinalIgnoreCase);
    }
}