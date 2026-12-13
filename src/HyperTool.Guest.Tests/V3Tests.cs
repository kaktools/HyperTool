using System.Text.Json;
using HyperTool.Models;
using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class V3Tests
{
    private sealed class IdlePeer : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken);
    }

    [Fact]
    public async Task UsbRelayDrainsAndStopsAfterOneSideCloses()
    {
        using var sender = new MemoryStream("usb"u8.ToArray());
        using var idle = new IdlePeer();
        await UsbStreamRelay.RunAsync(sender, idle, default).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal("usb"u8.ToArray(), idle.ToArray());
    }

    [Fact]
    public async Task BoundedReaderPreservesFollowingMessages()
    {
        var text = new string('ä', 8192);
        var lines = new BoundedLineReader(new StringReader(text + "\n2\r\n\nlast"), text.Length);
        Assert.Equal(text, await lines.ReadLineAsync(default));
        Assert.Equal("2", await lines.ReadLineAsync(default));
        Assert.Equal("", await lines.ReadLineAsync(default));
        Assert.Equal("last", await lines.ReadLineAsync(default));
        Assert.Null(await lines.ReadLineAsync(default));
    }

    [Fact]
    public async Task BoundedReaderRejectsOversizeBeforeNewline()
    {
        var lines = new BoundedLineReader(new StringReader(new string('x', 8193)), 8192);
        await Assert.ThrowsAsync<InvalidDataException>(() => lines.ReadLineAsync(default).AsTask());
    }

    [Fact]
    public void CommandsUseOnlyTheSocketIdentity()
    {
        var peer = Guid.NewGuid().ToString();
        var other = Guid.NewGuid().ToString();
        var network = new GuestVmNetworkSwitchCommandRequest { SourceVmId = other };
        var usb = new HostUsbShareCommandRequest { SourceVmId = other };
        Assert.Null(HyperVSocketHostIdentityHostListener.EnsureSourceVmId(network, ""));
        Assert.Null(HyperVSocketHostIdentityHostListener.EnsureSourceVmId(usb, Guid.Empty.ToString()));
        Assert.Equal(peer, HyperVSocketHostIdentityHostListener.EnsureSourceVmId(network, peer)?.SourceVmId);
        Assert.Equal(peer, HyperVSocketHostIdentityHostListener.EnsureSourceVmId(usb, peer)?.SourceVmId);
    }

    [Fact]
    public void SearchCombinesTermsWithoutRunningCommands()
    {
        var item = SearchTarget.Usb(new UsbIpDeviceInfo
        {
            BusId = "1-4", Description = "USB Audio", CustomName = "Headset", CustomComment = "Büro"
        }, () => throw new InvalidOperationException());
        Assert.Same(item, Assert.Single(SearchTarget.Find([item], "  HEAd   1-4 büro ")));
        Assert.Empty(SearchTarget.Find([item], "Audio Webcam"));
    }

    private const string Digest = "sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    [Theory]
    [InlineData("HyperTool-Setup", "HyperTool-Setup-3.1.0.exe", true)]
    [InlineData("HyperTool-Guest-Setup", "HyperTool-Guest-Setup-3.1.0.exe", true)]
    [InlineData("HyperTool-Guest-Setup", "HyperTool-Setup-3.1.0.exe", false)]
    [InlineData("HyperTool-Setup", "HyperTool-Guest-Setup-3.1.0.exe", false)]
    [InlineData("HyperTool-Guest-Setup", "HyperTool-Guestx86-Setup-3.1.0.exe", false)]
    [InlineData("HyperTool-Setup", "HyperTool-Setup-2.7.2.exe", false)]
    public void UpdateMustMatchRoleAndTag(string hint, string name, bool expected)
    {
        var url = $"https://github.com/KaKTools/HyperTool/releases/download/v3.1.0/{name}";
        var release = JsonSerializer.SerializeToElement(new { assets = new[] { new { name, browser_download_url = url, digest = Digest } } });
        Assert.Equal(expected, GitHubUpdateService.TryFindInstallerAsset(release, hint, "v3.1.0").HasValue);
        Assert.False(InstallerDownload.IsValidAsset(name, url.Replace("https:", "http:")));
        Assert.False(InstallerDownload.IsValidAsset(name, url.Replace("github.com", "example.org")));
        var unsigned = JsonSerializer.SerializeToElement(new { assets = new[] { new { name, browser_download_url = url } } });
        Assert.Null(GitHubUpdateService.TryFindInstallerAsset(unsigned, hint, "v3.1.0"));
    }

    [Theory]
    [InlineData("v2.7.2", false)]
    [InlineData("v3.0.0.0", false)]
    [InlineData("v3.0.0-beta.2", false)]
    [InlineData("latest", false)]
    [InlineData("3..9", false)]
    [InlineData("v3.0.1", true)]
    public void CompareVersion(string tag, bool newer) =>
        Assert.Equal(newer, GitHubUpdateService.CompareVersions("3.0.0", tag, null).HasUpdate);

    [Fact]
    public async Task ChecksumIsCheckedAgainstDownloadedBytes()
    {
        await InstallerDownload.VerifyAsync(new MemoryStream("abc"u8.ToArray()), Digest, default);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            InstallerDownload.VerifyAsync(new MemoryStream("abd"u8.ToArray()), Digest, default));
    }
}
