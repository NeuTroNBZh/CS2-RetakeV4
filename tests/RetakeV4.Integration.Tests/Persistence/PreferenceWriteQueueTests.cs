using RetakeV4.Domain.Common;
using RetakeV4.Domain.Loadouts;
using RetakeV4.Domain.Preferences;
using RetakeV4.Persistence;

namespace RetakeV4.Integration.Tests.Persistence;

public class PreferenceWriteQueueTests
{
    private static StoredPreference Preference(ulong steamId, string weapon) =>
        new(new PreferenceKey(steamId, TeamSide.T, "Mid"), new LoadoutPreference(weapon, null, false));

    [Fact]
    public async Task EnqueuedWrites_ReachTheStoreInOrder()
    {
        var repository = new FakePreferenceRepository();
        var queue = new PreferenceWriteQueue(repository, new ListLogger());
        queue.Enqueue(Preference(1, "weapon_mac10"));
        queue.Enqueue(Preference(1, "weapon_galilar"));
        await queue.DisposeAsync();
        Assert.Equal(new[] { "weapon_mac10", "weapon_galilar" }, repository.Upserts.Select(u => u.Preference.Primary));
    }

    [Fact]
    public async Task FailingWrite_IsLogged_AndDoesNotStopTheQueue()
    {
        // The failure is tied to the first write, not to timing: the queue may run both writes at any moment.
        var repository = new FakePreferenceRepository { FailUpsertFor = p => p.Key.SteamId == 1 };
        var logger = new ListLogger();
        var queue = new PreferenceWriteQueue(repository, logger);
        queue.Enqueue(Preference(1, "weapon_mac10"));
        queue.Enqueue(Preference(2, "weapon_galilar"));
        await queue.DisposeAsync();
        Assert.Equal("weapon_galilar", Assert.Single(repository.Upserts).Preference.Primary);
        Assert.NotEmpty(logger.Entries);
    }

    [Fact]
    public async Task WrittenCallback_RunsAfterEachAttempt_EvenOnFailure()
    {
        var repository = new FakePreferenceRepository { FailUpsertFor = p => p.Key.SteamId == 1 };
        var queue = new PreferenceWriteQueue(repository, new ListLogger());
        var written = new System.Collections.Concurrent.ConcurrentQueue<ulong>();
        queue.Enqueue(Preference(1, "weapon_mac10"), () => written.Enqueue(1));
        queue.Enqueue(Preference(2, "weapon_galilar"), () => written.Enqueue(2));
        await queue.DisposeAsync();
        Assert.Equal(new ulong[] { 1, 2 }, written);
    }

    [Fact]
    public async Task WritesDuringAnOutage_AreSavedWhenTheStoreIsBack_WithTheLatestChoiceOnly()
    {
        var repository = new FakePreferenceRepository { Unavailable = true };
        var queue = new PreferenceWriteQueue(repository, new ListLogger(), TimeSpan.FromMilliseconds(10));
        var written = new System.Collections.Concurrent.ConcurrentQueue<string>();
        queue.Enqueue(Preference(1, "weapon_mac10"), () => written.Enqueue("mac10"));
        queue.Enqueue(Preference(1, "weapon_galilar"), () => written.Enqueue("galilar"));
        await Task.Delay(100);
        Assert.Empty(written);
        repository.Unavailable = false;
        Assert.True(SpinWait.SpinUntil(() => written.Count == 2, TimeSpan.FromSeconds(5)));
        await queue.DisposeAsync();
        Assert.Equal("weapon_galilar", repository.Upserts[^1].Preference.Primary);
    }

    [Fact]
    public async Task WaitingWritesOfTheSameKey_KeepEveryChangedField()
    {
        var repository = new FakePreferenceRepository { Unavailable = true };
        var queue = new PreferenceWriteQueue(repository, new ListLogger(), TimeSpan.FromMilliseconds(10));
        var key = new PreferenceKey(1, TeamSide.T, "Mid");
        queue.Enqueue(new StoredPreference(key, new LoadoutPreference("weapon_ak47", null, false), PreferenceFields.Primary));
        queue.Enqueue(new StoredPreference(key, new LoadoutPreference("weapon_ak47", "weapon_tec9", false), PreferenceFields.Secondary));
        await Task.Delay(100);
        repository.Unavailable = false;
        await queue.DisposeAsync();
        Assert.Equal(PreferenceFields.Primary | PreferenceFields.Secondary, Assert.Single(repository.Upserts).Fields);
    }

    [Fact]
    public async Task StoppingDuringAnOutage_ReportsTheLostWrites()
    {
        var logger = new ListLogger();
        var queue = new PreferenceWriteQueue(new FakePreferenceRepository { Unavailable = true }, logger);
        queue.Enqueue(Preference(1, "weapon_mac10"));
        await queue.DisposeAsync();
        Assert.Single(logger.Entries);
    }
}
