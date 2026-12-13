using System.Net;
using System.Net.Sockets;
using System.Text;
using HyperTool.Models;
using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class UsbWorkflowTests
{
    private static UsbIpDeviceInfo Usb(string port = "1-7", string label = "") => new()
    {
        BusId = port, HardwareId = "abcd:0123", Description = "USB Adapter", CustomName = label
    };

    [Theory]
    [InlineData("")]
    [InlineData("host-share-hint:1-7")]
    [InlineData("5ddbed51-60c3-4ee2-bcdc-b4403a9d5052")]
    public void SharedAndUnsharedDevicesCanAttach(string guid)
    {
        var device = Usb();
        device.PersistedGuid = guid;
        Assert.True(UsbAutoConnectPolicy.IsCandidate(device));
        Assert.Equal("hardware:VID_ABCD&PID_0123", UsbAutoConnectPolicy.ProfileKey(device));
        device.ClientIpAddress = "127.0.0.1";
        Assert.Equal("Attached", device.StateText);
        Assert.False(UsbAutoConnectPolicy.IsCandidate(device));
    }

    [Fact]
    public void NeverAttachUnavailableDevices()
    {
        Assert.False(UsbAutoConnectPolicy.IsCandidate(Usb("")));
        Assert.False(UsbAutoConnectPolicy.IsCandidate(new() { BusId = "1-1", IsGuestConnectionBlocked = true }));
        Assert.False(UsbAutoConnectPolicy.IsCandidate(new() { BusId = "1-1", IsAttachedByOtherGuest = true }));
        Assert.False(UsbAutoConnectPolicy.IsCandidate(new() { BusId = "1-1", IsAttachedInCurrentGuest = true }));
        Assert.False(UsbAutoConnectPolicy.IsCandidate(new() { BusId = "1-1", InstanceId = "local" }));
    }

    [Theory]
    [InlineData("hardware:ABCD:0123")]
    [InlineData(@"Hardware:USB\VID_ABCD&PID_0123")]
    [InlineData("hardware:vid_abcd&pid_0123&rev_0002")]
    public void RepluggingAndChangedShareGuidPreserveHardwareProfiles(string key)
    {
        var device = Usb("2-4.1");
        device.HardwareIdentityKey = @"USB\VID_ABCD&PID_0123&REV_0002";
        device.PersistedGuid = "new";
        Assert.True(UsbAutoConnectPolicy.IsConfigured([key], [device], device));
        Assert.True(UsbAutoConnectPolicy.Compatible(device, Usb()));
        var other = Usb();
        other.HardwareId = "abcD:9999";
        Assert.False(UsbAutoConnectPolicy.Compatible(device, other));
        Assert.False(UsbAutoConnectPolicy.IsConfigured([key], [device, other], other));
        Assert.False(UsbAutoConnectPolicy.IsConfigured(["busid:1-7", "guid:host-share-hint:1-7"], [other], other));
    }

    [Fact]
    public void SimilarDevicesKeepIndependentProfiles()
    {
        var a = Usb("1-1", "Blue");
        var b = Usb("2-2", "Red");
        var keys = UsbAutoConnectPolicy.Update([], a, true);
        Assert.False(UsbAutoConnectPolicy.IsConfigured(keys, [b], b));
        keys = UsbAutoConnectPolicy.Update(keys, b, true);
        Assert.Equal(2, keys.Count);
        Assert.True(UsbAutoConnectPolicy.IsConfigured(keys, [a, b], a));
        Assert.True(UsbAutoConnectPolicy.IsConfigured(keys, [a, b], b));
        keys = UsbAutoConnectPolicy.Update(keys, a, false);
        Assert.Single(keys);
        Assert.True(UsbAutoConnectPolicy.IsConfigured(keys, [a, b], b));
        Assert.False(UsbAutoConnectPolicy.IsConfigured(keys, [a, b], a));
        a.CustomName = "rEd";
        Assert.False(UsbAutoConnectPolicy.IsConfigured(keys, [a, b], b));
        Assert.False(UsbAutoConnectPolicy.IsConfigured(["hardware:abcd:0123"], [a, b], a));
    }

    [Theory]
    [InlineData(RefreshReason.PushNotification, true, true)]
    [InlineData(RefreshReason.PushNotification, false, false)]
    [InlineData(RefreshReason.Manual, true, true)]
    [InlineData(RefreshReason.Background, false, true)]
    [InlineData(RefreshReason.Disconnect, true, false)]
    [InlineData(RefreshReason.Connect, true, false)]
    public void RefreshRespectsContext(RefreshReason reason, bool force, bool expected)
    {
        Assert.Equal(expected, UsbAutoConnectPolicy.ShouldReconcile(reason, false, force, true, true));
        Assert.False(UsbAutoConnectPolicy.ShouldReconcile(reason, true, force, true, true));
        Assert.False(UsbAutoConnectPolicy.ShouldReconcile(reason, false, force, false, true));
        Assert.False(UsbAutoConnectPolicy.ShouldReconcile(reason, false, force, true, false));
    }

    [Fact]
    public void HostPushAndUsbipOutputReferToSameDeviceAcrossPortChange()
    {
        var host = Usb();
        host.InstanceId = "host-local";
        host.PersistedGuid = "previous";
        var frame = HyperVSocketUsbChangeNotificationHostListener.BuildUsbShareChangedPayload([host]);
        Assert.True(HyperVSocketUsbChangeNotificationGuestSubscriber.TryParseUsbShareChangedEvent(
            Encoding.UTF8.GetString(frame), out var pushed));
        var key = UsbAutoConnectPolicy.ProfileKey(Assert.Single(pushed.HostDevices));
        var actual = Assert.Single(UsbIpdCliService.ParseRemoteUsbList("   4-6.1: Other friendly name (ABCD:0123)\r\n"));
        Assert.True(UsbAutoConnectPolicy.IsCandidate(actual));
        Assert.True(UsbAutoConnectPolicy.IsConfigured([key], [actual], actual));
    }

    [Fact]
    public async Task LargeThenEmptyInventoryArriveAsTwoCompleteFrames()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = limit.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { SendBufferSize = 1024 };
        await sender.ConnectAsync(listener.LocalEndpoint, token);
        using var receiver = await listener.AcceptSocketAsync(token);
        using var reader = new StreamReader(new NetworkStream(receiver));
        var catalog = Enumerable.Range(1, 200).Select(i => Usb($"1-{i}", new string('ü', 600))).ToArray();
        foreach (var devices in new[] { catalog, Array.Empty<UsbIpDeviceInfo>() })
        {
            var bytes = HyperVSocketUsbChangeNotificationHostListener.BuildUsbShareChangedPayload(devices);
            var sending = HyperVSocketUsbChangeNotificationHostListener.SendFrameAsync(sender, bytes, token);
            var line = await reader.ReadLineAsync(token);
            await sending;
            Assert.NotNull(line);
            Assert.True(HyperVSocketUsbChangeNotificationGuestSubscriber.TryParseUsbShareChangedEvent(line, out var envelope));
            Assert.True(envelope.HasCatalogSnapshot);
            Assert.Equal(devices.Length, envelope.HostDevices.Count);
            Assert.NotEmpty(envelope.EventId);
        }
    }
}
