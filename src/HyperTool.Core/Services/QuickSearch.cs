using HyperTool.Models;

namespace HyperTool.Services;

public sealed record SearchTarget(string Title, string Keywords, Func<Task> Open)
{
    public static SearchTarget Usb(UsbIpDeviceInfo device, Func<Task> open) =>
        new($"USB  ·  {device.DeviceDisplayName}",
            $"{device.Description} {device.CustomName} {device.CustomComment} {device.HardwareId} {device.AttachedGuestComputerName}", open);

    public static IEnumerable<SearchTarget> Find(IEnumerable<SearchTarget> targets, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var target in targets)
        {
            if (words.All(word => target.Title.Contains(word, StringComparison.OrdinalIgnoreCase)
                || target.Keywords.Contains(word, StringComparison.OrdinalIgnoreCase)))
                yield return target;
        }
    }
}
