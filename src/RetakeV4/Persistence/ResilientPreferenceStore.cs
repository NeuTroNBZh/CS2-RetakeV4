using System.Data.Common;
using Microsoft.Extensions.Logging;
using RetakeV4.Domain.Preferences;

namespace RetakeV4.Persistence;

public sealed class ResilientPreferenceStore : IPreferenceRepository
{
    private static readonly TimeSpan InitialBackoff = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    private readonly IPreferenceRepository _inner;
    private readonly ILogger _logger;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _initialization = new(1, 1);
    private volatile bool _initialized;
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;
    private TimeSpan _backoff = InitialBackoff;

    public ResilientPreferenceStore(IPreferenceRepository inner, ILogger logger, Func<DateTimeOffset> clock)
    {
        _inner = inner;
        _logger = logger;
        _clock = clock;
    }

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                return _clock() >= _retryAt;
            }
        }
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        if (!IsAvailable)
        {
            return;
        }
        var startedAt = _clock();
        try
        {
            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            MarkHealthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            MarkFailed(ex, "initialize", startedAt);
        }
    }

    public async Task<IReadOnlyList<StoredPreference>> LoadAsync(ulong steamId, CancellationToken ct)
    {
        if (!IsAvailable)
        {
            return Array.Empty<StoredPreference>();
        }
        var startedAt = _clock();
        try
        {
            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            var result = await _inner.LoadAsync(steamId, ct).ConfigureAwait(false);
            MarkHealthy();
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            MarkFailed(ex, "load", startedAt);
            return Array.Empty<StoredPreference>();
        }
    }

    public Task<PlayerSnapshot?> SnapshotAsync(ulong steamId, CancellationToken ct) =>
        GuardedAsync("load", () => _inner.SnapshotAsync(steamId, ct), ct);

    public Task<IReadOnlyDictionary<ulong, string>?> StampsAsync(IReadOnlyCollection<ulong> steamIds, CancellationToken ct) =>
        GuardedAsync("check", () => _inner.StampsAsync(steamIds, ct), ct);

    public async Task<bool> PublishCatalogAsync(PublishedCatalog catalog, CancellationToken ct) =>
        await GuardedAsync<object>("publish catalog", async () =>
            await _inner.PublishCatalogAsync(catalog, ct).ConfigureAwait(false) ? new object() : null, ct).ConfigureAwait(false) is not null;

    private async Task<T?> GuardedAsync<T>(string operation, Func<Task<T?>> action, CancellationToken ct) where T : class
    {
        if (!IsAvailable)
        {
            return null;
        }
        var startedAt = _clock();
        try
        {
            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            var result = await action().ConfigureAwait(false);
            MarkHealthy();
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            MarkFailed(ex, operation, startedAt);
            return null;
        }
    }

    public async Task<bool> UpsertAsync(StoredPreference preference, CancellationToken ct)
    {
        if (!IsAvailable)
        {
            return false;
        }
        var startedAt = _clock();
        try
        {
            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            await _inner.UpsertAsync(preference, ct).ConfigureAwait(false);
            MarkHealthy();
            return true;
        }
        catch (DbException ex) when (IsRefusal(ex))
        {
            MarkHealthy();
            _logger.LogWarning(ex, "Preference of {SteamId} refused by the database and dropped", preference.Key.SteamId);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            MarkFailed(ex, "save", startedAt);
            return false;
        }
    }

    // SQLSTATE classes 22 (invalid data) and 23 (constraint): the database works, the same write would fail again.
    private static bool IsRefusal(DbException ex) =>
        ex.SqlState is { } state && (state.StartsWith("22", StringComparison.Ordinal) || state.StartsWith("23", StringComparison.Ordinal));

    public async Task ImportAsync(IReadOnlyList<StoredPreference> preferences, CancellationToken ct)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _inner.ImportAsync(preferences, ct).ConfigureAwait(false);
    }

    // Operations issued while the schema is being created wait for it instead of failing on a missing table.
    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (_initialized)
        {
            return;
        }
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_initialized)
            {
                await _inner.InitializeAsync(ct).ConfigureAwait(false);
                _initialized = true;
            }
        }
        finally
        {
            _initialization.Release();
        }
    }

    private void MarkHealthy()
    {
        lock (_gate)
        {
            _backoff = InitialBackoff;
        }
    }

    // Operations already running when the outage began fail together: they are one incident and extend the backoff once.
    private void MarkFailed(Exception ex, string operation, DateTimeOffset startedAt)
    {
        TimeSpan wait;
        lock (_gate)
        {
            if (startedAt < _retryAt)
            {
                return;
            }
            wait = _backoff;
            _retryAt = _clock() + wait;
            _backoff = TimeSpan.FromTicks(Math.Min(_backoff.Ticks * 2, MaxBackoff.Ticks));
        }
        _logger.LogWarning(ex, "Preference database unavailable ({Operation}); using defaults, retrying in {Seconds}s", operation, wait.TotalSeconds);
    }
}
