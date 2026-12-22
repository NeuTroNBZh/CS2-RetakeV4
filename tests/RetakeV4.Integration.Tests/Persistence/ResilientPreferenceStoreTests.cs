using RetakeV4.Domain.Common;
using RetakeV4.Domain.Loadouts;
using RetakeV4.Domain.Preferences;
using RetakeV4.Persistence;

namespace RetakeV4.Integration.Tests.Persistence;

public class ResilientPreferenceStoreTests
{
    private readonly FakePreferenceRepository _inner = new();
    private readonly ListLogger _logger = new();
    private DateTimeOffset _now = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    private ResilientPreferenceStore Store() => new(_inner, _logger, () => _now);

    private static StoredPreference Preference(ulong steamId) =>
        new(new PreferenceKey(steamId, TeamSide.CT, "FullBuy"), new LoadoutPreference("weapon_m4a1", null, false));

    [Fact]
    public async Task HealthyRepository_IsUsedDirectly()
    {
        _inner.Stored.Add(Preference(1));
        var store = Store();
        Assert.Single(await store.LoadAsync(1, CancellationToken.None));
        Assert.True(store.IsAvailable);
    }

    [Fact]
    public async Task Failure_ReturnsEmpty_LogsOnce_AndSkipsCallsDuringBackoff()
    {
        _inner.Fail = true;
        var store = Store();
        Assert.Empty(await store.LoadAsync(1, CancellationToken.None));
        Assert.Empty(await store.LoadAsync(1, CancellationToken.None));
        await store.UpsertAsync(Preference(1), CancellationToken.None);
        Assert.Equal(1, _inner.LoadCalls);
        Assert.Single(_logger.Entries);
        Assert.False(store.IsAvailable);
    }

    [Fact]
    public async Task AfterBackoff_RepositoryIsRetried_AndSuccessRecovers()
    {
        _inner.Fail = true;
        var store = Store();
        await store.LoadAsync(1, CancellationToken.None);
        _inner.Fail = false;
        _now = _now.AddSeconds(6);
        await store.LoadAsync(1, CancellationToken.None);
        Assert.Equal(2, _inner.LoadCalls);
        Assert.True(store.IsAvailable);
    }

    [Fact]
    public async Task ConsecutiveFailures_DoubleTheBackoff()
    {
        _inner.Fail = true;
        var store = Store();
        await store.LoadAsync(1, CancellationToken.None);
        _now = _now.AddSeconds(6);
        await store.LoadAsync(1, CancellationToken.None);
        _now = _now.AddSeconds(6);
        await store.LoadAsync(1, CancellationToken.None);
        Assert.Equal(2, _inner.LoadCalls);
        _now = _now.AddSeconds(5);
        await store.LoadAsync(1, CancellationToken.None);
        Assert.Equal(3, _inner.LoadCalls);
    }

    [Fact]
    public async Task FailuresOfTheSameIncident_ExtendTheBackoffOnce()
    {
        _inner.LoadGate = new TaskCompletionSource();
        var store = Store();
        var loads = Enumerable.Range(1, 10).Select(i => store.LoadAsync((ulong)i, CancellationToken.None)).ToList();
        _inner.Fail = true;
        _inner.LoadGate.SetResult();
        await Task.WhenAll(loads);
        Assert.Single(_logger.Entries);
        _now = _now.AddSeconds(5);
        Assert.True(store.IsAvailable);
    }

    [Fact]
    public async Task Import_PropagatesFailures()
    {
        _inner.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store().ImportAsync(new[] { Preference(1) }, CancellationToken.None));
    }

    [Fact]
    public async Task NoOpRepository_StoresNothing()
    {
        var repository = new NoOpPreferenceRepository();
        await repository.UpsertAsync(Preference(1), CancellationToken.None);
        await repository.ImportAsync(new[] { Preference(1) }, CancellationToken.None);
        Assert.Empty(await repository.LoadAsync(1, CancellationToken.None));
    }

    [Fact]
    public async Task FirstOperation_InitializesTheRepositoryOnce()
    {
        var store = Store();
        await store.LoadAsync(1, CancellationToken.None);
        await store.UpsertAsync(Preference(1), CancellationToken.None);
        Assert.Equal(1, _inner.InitializeCalls);
        Assert.True(_inner.Initialized);
    }

    [Fact]
    public async Task FailedInitialization_IsRetriedAfterBackoff()
    {
        _inner.FailInitialize = true;
        var store = Store();
        await store.InitializeAsync(CancellationToken.None);
        Assert.False(store.IsAvailable);
        Assert.Empty(await store.LoadAsync(1, CancellationToken.None));
        Assert.Equal(0, _inner.LoadCalls);
        _inner.FailInitialize = false;
        _now = _now.AddSeconds(6);
        await store.LoadAsync(1, CancellationToken.None);
        Assert.Equal(2, _inner.InitializeCalls);
        Assert.Equal(1, _inner.LoadCalls);
        Assert.True(store.IsAvailable);
    }

    [Fact]
    public async Task Import_InitializesFirst()
    {
        await Store().ImportAsync(new[] { Preference(1) }, CancellationToken.None);
        Assert.True(_inner.Initialized);
        Assert.Single(_inner.Stored);
    }

    [Fact]
    public async Task Import_PropagatesInitializationFailures()
    {
        _inner.FailInitialize = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store().ImportAsync(new[] { Preference(1) }, CancellationToken.None));
    }

    [Fact]
    public async Task Snapshot_AndStamps_AreNull_WhenTheDatabaseIsDown()
    {
        _inner.Fail = true;
        var store = Store();
        Assert.Null(await store.SnapshotAsync(1, CancellationToken.None));
        Assert.Null(await store.StampsAsync(new ulong[] { 1 }, CancellationToken.None));
        await store.PublishCatalogAsync(new PublishedCatalog("default", 1, "{}"), CancellationToken.None);
        Assert.Single(_logger.Entries);
    }

    [Fact]
    public async Task Snapshot_AndStamps_PassThrough_WhenHealthy()
    {
        _inner.Stored.Add(Preference(1));
        _inner.StampValues[1] = "s1";
        var store = Store();
        Assert.Equal("s1", (await store.SnapshotAsync(1, CancellationToken.None))!.Stamp);
        Assert.Equal("s1", (await store.StampsAsync(new ulong[] { 1 }, CancellationToken.None))![1]);
        await store.PublishCatalogAsync(new PublishedCatalog("default", 1, "{}"), CancellationToken.None);
        Assert.Single(_inner.Published);
    }

    [Fact]
    public async Task Upsert_TellsWhetherTheWriteMustBeRetried()
    {
        var store = Store();
        Assert.True(await store.UpsertAsync(Preference(1), CancellationToken.None));
        _inner.Fail = true;
        Assert.False(await store.UpsertAsync(Preference(1), CancellationToken.None));
        Assert.False(await store.UpsertAsync(Preference(1), CancellationToken.None));
    }

    [Fact]
    public async Task RefusedWrite_IsDropped_WithoutDeclaringTheDatabaseDown()
    {
        _inner.FailUpsertFor = _ => true;
        _inner.UpsertError = new RefusedWriteException();
        var store = Store();
        Assert.True(await store.UpsertAsync(Preference(1), CancellationToken.None));
        Assert.True(store.IsAvailable);
        Assert.Single(_logger.Entries);
    }

    private sealed class RefusedWriteException : System.Data.Common.DbException
    {
        public override string? SqlState => "22001";
    }
}
