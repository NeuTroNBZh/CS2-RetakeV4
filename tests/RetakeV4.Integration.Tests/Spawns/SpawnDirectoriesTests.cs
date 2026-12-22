using RetakeV4.Adapters;
using RetakeV4.Domain.Common;
using RetakeV4.Domain.Geometry;
using RetakeV4.Domain.Spawns;
using RetakeV4.Modules.Spawns;

namespace RetakeV4.Integration.Tests.Spawns;

public sealed class SpawnDirectoriesTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly SpawnDirectories _directories;

    public SpawnDirectoriesTests() =>
        _directories = SpawnDirectories.Of(Path.Combine(_dir.Path, "plugins", "RetakeV4"));

    public void Dispose() => _dir.Dispose();

    private SpawnFileStore Store() => new(_directories.Custom, _directories.Shipped);

    private static SpawnPoint[] Spawns(int count) => Enumerable.Range(0, count)
        .Select(i => new SpawnPoint(Guid.NewGuid(), TeamSide.T, BombSite.A, false, new Vec3(i, 2f, 3f), new ViewAngles(0f, 90f)))
        .ToArray();

    [Fact]
    public void ShippedSpawns_AreUsed_UntilTheMapIsSaved()
    {
        new SpawnFileStore(_directories.Shipped).Save("de_mirage", Spawns(1));
        var shipped = Store().Load("de_mirage");
        Assert.Single(shipped.Spawns);
        Assert.False(shipped.IsCustom);
        Store().Save("de_mirage", Spawns(2));
        var custom = Store().Load("de_mirage");
        Assert.Equal(2, custom.Spawns.Count);
        Assert.True(custom.IsCustom);
    }

    [Fact]
    public void Update_OfThePluginFolder_KeepsTheEditedSpawns()
    {
        new SpawnFileStore(_directories.Shipped).Save("de_mirage", Spawns(1));
        Store().Save("de_mirage", Spawns(2));
        Directory.Delete(_directories.Shipped, true);
        new SpawnFileStore(_directories.Shipped).Save("de_mirage", Spawns(3));
        Assert.Equal(2, Store().Load("de_mirage").Spawns.Count);
    }

    [Fact]
    public void Save_NeverTouchesTheShippedFile()
    {
        new SpawnFileStore(_directories.Shipped).Save("de_mirage", Spawns(1));
        Store().Save("de_mirage", Spawns(2));
        Assert.Single(new SpawnFileStore(_directories.Shipped).Load("de_mirage").Spawns);
    }

    [Fact]
    public void Maps_ListsBothFoldersOnce()
    {
        Assert.Empty(_directories.Maps());
        new SpawnFileStore(_directories.Shipped).Save("de_mirage", Spawns(1));
        Store().Save("de_mirage", Spawns(1));
        Store().Save("de_custom", Spawns(1));
        Assert.Equal(new[] { "de_custom", "de_mirage" }, _directories.Maps().Order(StringComparer.Ordinal));
    }
}
