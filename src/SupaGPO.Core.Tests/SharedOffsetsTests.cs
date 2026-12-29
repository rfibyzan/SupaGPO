using SupaGPO.Core.Offsets;

namespace SupaGPO.Core.Tests;

public sealed class SharedOffsetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "supa-offsets-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Dump(string version, DateTime writtenUtc)
    {
        string dir = Directory.CreateDirectory(Path.Combine(_root, version)).FullName;
        string path = Path.Combine(dir, "offsets.json");
        File.WriteAllText(path, $"{{\"Roblox Version\":\"{version}\",\"Offsets\":{{\"Player\":{{\"LocalPlayer\":280}}}}}}");
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    [Fact]
    public void Find_ReturnsOnlyTheDumpOfThatBuild()
    {
        string path = Dump("version-aaa111", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(path, SharedOffsets.Find("version-aaa111", _root)?.Path);
        Assert.Null(SharedOffsets.Find("version-bbb222", _root));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("version-")]
    [InlineData("aaa111")]
    [InlineData(@"version-..\version-aaa111")]
    public void Find_RejectsNamesThatAreNotARobloxBuild(string? version)
    {
        Dump("version-aaa111", DateTime.UtcNow);
        Assert.Null(SharedOffsets.Find(version, _root));
    }

    [Fact]
    public void Find_ANewDumpOfTheSameBuildIsADifferentFile()
    {
        var first = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        Dump("version-aaa111", first);
        var before = SharedOffsets.Find("version-aaa111", _root);
        Assert.Equal(before, SharedOffsets.Find("version-aaa111", _root));

        Dump("version-aaa111", first.AddMinutes(5));
        Assert.NotEqual(before, SharedOffsets.Find("version-aaa111", _root));
    }

    [Fact]
    public void FindNewest_PicksTheLatestDump_AndIgnoresEmptyFolders()
    {
        var day = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        Dump("version-old", day);
        string newest = Dump("version-new", day.AddDays(7));
        Directory.CreateDirectory(Path.Combine(_root, "version-empty"));

        Assert.Equal(newest, SharedOffsets.FindNewest(_root)?.Path);
    }

    [Fact]
    public void FindNewest_WithoutASharedFolder_IsNull() => Assert.Null(SharedOffsets.FindNewest(_root));

    [Fact]
    public void ADumpLoadsAndMatchesItsBuild()
    {
        var snap = OffsetsSnapshot.LoadFromFile(Dump("version-aaa111", DateTime.UtcNow));

        Assert.NotNull(snap);
        Assert.True(snap.MatchesRobloxVersion("version-aaa111"));
        Assert.False(snap.MatchesRobloxVersion("version-bbb222"));
        Assert.True(snap.TryResolve("Player.LocalPlayer", out long lp));
        Assert.Equal(280, lp);
    }
}
