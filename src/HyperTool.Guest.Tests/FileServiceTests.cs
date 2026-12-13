using HyperTool.Models;
using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class FileServiceTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("HyperTool-test-");
    private readonly HostSharedFolderDefinition _share;
    private readonly HyperVSocketFileHostListener _server;

    public FileServiceTests()
    {
        _share = new() { LocalPath = _root.FullName, ShareName = "Test" };
        _server = new(() => [_share]);
    }

    private Task<HostFileServiceResponse> Send(string op, string path, string target = "", string data = "") =>
        _server.ProcessRequestAsync(new HostFileServiceRequest
        {
            Operation = op, ShareId = _share.Id, RelativePath = path,
            TargetRelativePath = target, Overwrite = true, Recursive = true, DataBase64 = data
        }, CancellationToken.None);

    [Theory]
    [InlineData("..")]
    [InlineData("one/../two")]
    [InlineData("sub/.. /data")]
    [InlineData("test.txt:stream")]
    [InlineData("file.")]
    [InlineData("NUL.txt")]
    [InlineData(@"\\server\share")]
    [InlineData(@"C:\Other")]
    public async Task InvalidPathsAreRejected(string path) =>
        Assert.Equal("invalid-path", (await Send("metadata", path)).ErrorCode);

    [Fact]
    public async Task RootIsReadableButProtected()
    {
        Assert.True((await Send("list-directory", "")).Success);
        Assert.Equal("invalid-path", (await Send("delete", "/")).ErrorCode);
        Assert.Equal("invalid-path", (await Send("move", "", "sub")).ErrorCode);
        Assert.Equal("invalid-path", (await Send("move", "sub", "")).ErrorCode);
        Assert.True(Directory.Exists(_root.FullName));
    }

    [Fact]
    public async Task WriteReturnsMetadataAndSupportsRename()
    {
        var data = Convert.ToBase64String("Hallo V3"u8);
        var write = await Send("write-file", "sub/Ä.txt", data: data);
        Assert.True(write.Success);
        Assert.Equal(8, write.Size);
        Assert.NotNull(write.LastWriteTimeUtc);
        Assert.True((await Send("write-file", "target.txt")).Success);
        Assert.True((await Send("move", "sub/Ä.txt", "target.txt")).Success);
        Assert.Equal(data, (await Send("read-file", "target.txt")).DataBase64);
        Assert.True((await Send("delete", "target.txt")).Success);
    }

    [Fact]
    public async Task DirectoryCollisionPreservesBothSides()
    {
        Assert.True((await Send("create-directory", "one")).Success);
        Assert.True((await Send("write-file", "two/keep.txt")).Success);
        Assert.Equal("already-exists", (await Send("move", "one", "two")).ErrorCode);
        Assert.True((await Send("metadata", "two/keep.txt")).Exists);
        Assert.True((await Send("metadata", "one")).Exists);
    }

    [Theory]
    [InlineData("write-file")]
    [InlineData("delete")]
    [InlineData("move")]
    [InlineData("create-directory")]
    [InlineData("set-length")]
    public async Task MutationsRespectReadOnlyAndNeverReplay(string op)
    {
        _share.ReadOnly = true;
        Assert.Equal("read-only", (await Send(op, "child")).ErrorCode);
        Assert.False(HyperVSocketFileGuestClient.CanReplay(op));
        _share.Enabled = false;
        Assert.Equal("share-not-found", (await Send(op, "child")).ErrorCode);
    }

    [Fact]
    public void AtomicConfigKeepsLastVersionOnLockedTarget()
    {
        var path = Path.Combine(_root.FullName, "config.json");
        AtomicConfigFile.Write(path, "old");
        AtomicConfigFile.Write(path, "new");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => AtomicConfigFile.Write(path, "uncommitted"));
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(_root.GetFiles());
    }

    [Fact]
    public void GuestReadDoesNotRewriteUnchangedBackgroundSetting()
    {
        var path = Path.Combine(_root.FullName, "guest.json");
        GuestConfigService.Save(path, new GuestConfig { Usb = new GuestUsbSettings { BackgroundCommunicationEnabled = true } });
        var before = File.GetLastWriteTimeUtc(path);
        using var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var config = GuestConfigService.LoadOrCreate(path, out var created);
        Assert.False(created);
        Assert.True(config.Usb.BackgroundCommunicationEnabled);
        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
        Assert.Single(_root.GetFiles());
    }

    public void Dispose()
    {
        _server.Dispose();
        _root.Delete(recursive: true);
    }
}
