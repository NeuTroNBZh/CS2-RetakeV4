using RetakeV4.Domain.Common;
using RetakeV4.Domain.Loadouts;
using RetakeV4.Domain.Preferences;
using RetakeV4.Persistence;

namespace RetakeV4.Integration.Tests.Persistence;

public class MySqlPreferenceRepositoryTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("RETAKEV4_MYSQL_TEST");

    [MySqlFact]
    public async Task RoundTrip_WhenAMySqlServerIsConfigured()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return;
        }
        var repository = new MySqlPreferenceRepository(ConnectionString);
        await repository.InitializeAsync(CancellationToken.None);
        var steamId = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var preference = new StoredPreference(new PreferenceKey(steamId, TeamSide.CT, "FullBuy"), new LoadoutPreference("weapon_m4a1", "weapon_deagle", true));
        await repository.UpsertAsync(preference, CancellationToken.None);
        await repository.UpsertAsync(preference with { Preference = preference.Preference with { Primary = "weapon_aug" } }, CancellationToken.None);
        var loaded = Assert.Single(await repository.LoadAsync(steamId, CancellationToken.None));
        Assert.Equal("weapon_aug", loaded.Preference.Primary);
        Assert.True(loaded.Preference.AwpOptIn);
    }

    [Fact]
    public async Task Upsert_OverAnExistingRow_OnlyWritesTheChangedFields_WhenAMySqlServerIsConfigured()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return;
        }
        var repository = new MySqlPreferenceRepository(ConnectionString);
        await repository.InitializeAsync(CancellationToken.None);
        var key = new PreferenceKey((ulong)Random.Shared.NextInt64(1, long.MaxValue), TeamSide.T, "Mid");
        await repository.UpsertAsync(new StoredPreference(key, new LoadoutPreference("weapon_mac10", "weapon_deagle", true)), CancellationToken.None);
        var stale = new LoadoutPreference("weapon_galilar", "weapon_glock", false);
        await repository.UpsertAsync(new StoredPreference(key, stale, PreferenceFields.Primary), CancellationToken.None);
        Assert.Equal(new LoadoutPreference("weapon_galilar", "weapon_deagle", true), Assert.Single(await repository.LoadAsync(key.SteamId, CancellationToken.None)).Preference);
    }

    [Fact]
    public void Constructor_RejectsBlankConnectionString() =>
        Assert.Throws<ArgumentException>(() => new MySqlPreferenceRepository(" "));

    [MySqlFact]
    public async Task StampsSnapshotAndCatalog_WhenAMySqlServerIsConfigured()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return;
        }
        var repository = new MySqlPreferenceRepository(ConnectionString);
        await repository.InitializeAsync(CancellationToken.None);
        var steamId = (ulong)Random.Shared.NextInt64(1, long.MaxValue) + (ulong)long.MaxValue;
        var preference = new StoredPreference(new PreferenceKey(steamId, TeamSide.T, "Mid"), new LoadoutPreference("weapon_mac10", null, false));
        await repository.UpsertAsync(preference, CancellationToken.None);
        var stamps = await repository.StampsAsync(new[] { steamId }, CancellationToken.None);
        var snapshot = await repository.SnapshotAsync(steamId, CancellationToken.None);
        Assert.Equal(stamps![steamId], snapshot!.Stamp);
        Assert.Equal(preference, Assert.Single(snapshot.Preferences));
        await repository.PublishCatalogAsync(new PublishedCatalog("test", 1, """{"roundTypes":[]}"""), CancellationToken.None);
    }
}
