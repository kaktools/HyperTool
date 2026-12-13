using HyperTool.Models;
using System.Text.RegularExpressions;

namespace HyperTool.Services;

public static class UsbAutoConnectPolicy
{
    private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    public static bool ShouldReconcile(RefreshReason reason, bool startupFastPath, bool forceIdentity,
        bool remote, bool hostEnabled) =>
        remote && hostEnabled && !startupFastPath &&
        (reason != RefreshReason.PushNotification || forceIdentity) &&
        reason is not (RefreshReason.Connect or RefreshReason.Disconnect);

    // A persisted GUID describes a host share. Already shared devices may attach.
    public static bool IsCandidate(UsbIpDeviceInfo device) =>
        !string.IsNullOrWhiteSpace(device.BusId) && !device.IsConnected &&
        !device.IsAttached && !device.IsAttachedInCurrentGuest &&
        !device.IsAttachedByOtherGuest && !device.IsGuestConnectionBlocked;

    public static string NormalizeHardware(string? value)
    {
        var id = value?.Trim().ToUpperInvariant() ?? "";
        if (id.StartsWith("USB\\", StringComparison.Ordinal)) id = id[4..];
        if (Regex.IsMatch(id, "^[0-9A-F]{4}:[0-9A-F]{4}$"))
            return $"VID_{id[..4]}&PID_{id[5..]}";
        return id;
    }

    public static string Hardware(UsbIpDeviceInfo device) =>
        NormalizeHardware(string.IsNullOrWhiteSpace(device.HardwareIdentityKey)
            ? device.HardwareId : device.HardwareIdentityKey);

    public static bool Compatible(UsbIpDeviceInfo a, UsbIpDeviceInfo b)
    {
        var left = Hardware(a);
        var right = Hardware(b);
        return left.Length == 0 || right.Length == 0 || left == right ||
            left.StartsWith(right + "&REV_", StringComparison.Ordinal) ||
            right.StartsWith(left + "&REV_", StringComparison.Ordinal);
    }

    private static string Label(UsbIpDeviceInfo device) =>
        (string.IsNullOrWhiteSpace(device.CustomName) ? device.CustomComment : device.CustomName)?.Trim() ?? "";

    // Read older host, transport and guest formats. Never use a different label as a fallback.
    private static IEnumerable<string> Aliases(UsbIpDeviceInfo device)
    {
        var hw = Hardware(device);
        if (hw.Length > 0)
        {
            yield return "hardware:" + hw;
            if (hw.Contains("&REV_", StringComparison.Ordinal)) yield return "hardware:" + hw.Split("&REV_")[0];
        }
        if (!string.IsNullOrWhiteSpace(device.DeviceIdentityKey)) yield return device.DeviceIdentityKey.Trim();
        if (!string.IsNullOrWhiteSpace(device.PersistedGuid)) yield return "guid:" + device.PersistedGuid.Trim();
        if (!string.IsNullOrWhiteSpace(device.InstanceId)) yield return "instance:" + device.InstanceId.Trim();
        if (!string.IsNullOrWhiteSpace(device.Description)) yield return "description:" + device.Description.Trim();
        if (!string.IsNullOrWhiteSpace(device.BusId))
        {
            yield return "busid:" + device.BusId.Trim();
            yield return "guid:host-share-hint:" + device.BusId.Trim();
        }
    }

    private static bool IsPortOnly(string id) =>
        id.StartsWith("busid:", StringComparison.OrdinalIgnoreCase) ||
        id.StartsWith("guid:host-share-hint:", StringComparison.OrdinalIgnoreCase);

    private static bool Matches(string key, UsbIpDeviceInfo device)
    {
        key = key.Trim();
        var marker = key.IndexOf("|meta:", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0 && !Comparer.Equals(key[(marker + 6)..], Label(device))) return false;
        var id = marker < 0 ? key : key[..marker];
        if (IsPortOnly(id) && (marker < 0 || Label(device).Length == 0)) return false;
        if (id.StartsWith("hardware:", StringComparison.OrdinalIgnoreCase))
            id = "hardware:" + NormalizeHardware(id[9..]);
        return Aliases(device).Contains(id, Comparer);
    }

    public static bool IsConfigured(IEnumerable<string> keys, IReadOnlyList<UsbIpDeviceInfo> catalog, UsbIpDeviceInfo device) =>
        keys.Any(key => !string.IsNullOrWhiteSpace(key) && Matches(key, device)
            && !catalog.Any(other => !string.IsNullOrWhiteSpace(other.BusId)
                && !Comparer.Equals(other.BusId, device.BusId) && Matches(key, other)));

    public static string ProfileKey(UsbIpDeviceInfo device)
    {
        var id = Aliases(device).FirstOrDefault(id => !IsPortOnly(id));
        if (string.IsNullOrEmpty(id) || Comparer.Equals(id, "description:USB Device")) return "";
        var label = Label(device);
        return label.Length == 0 ? id : id + "|meta:" + label.ToUpperInvariant();
    }

    public static List<string> Update(IEnumerable<string> keys, UsbIpDeviceInfo device, bool enabled)
    {
        var updated = keys.Where(key => !string.IsNullOrWhiteSpace(key) && !Matches(key, device))
            .Distinct(Comparer).ToList();
        if (enabled && ProfileKey(device) is { Length: > 0 } key) updated.Add(key);
        return updated;
    }
}
