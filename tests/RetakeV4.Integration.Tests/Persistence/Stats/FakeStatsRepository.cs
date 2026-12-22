using RetakeV4.Domain.Stats;
using RetakeV4.Persistence.Stats;

namespace RetakeV4.Integration.Tests.Persistence.Stats;

internal sealed class FakeStatsRepository : IStatsRepository
{
    private readonly object _lock = new();
    private readonly List<string> _calls = new();
    private long _nextId = 1;

    public Task InitBlock { get; set; } = Task.CompletedTask;

    // Number of InitializeAsync calls that throw before one succeeds (int.MaxValue: the database never comes up).
    public int InitFailuresLeft { get; set; }

    public int InitCalls { get; private set; }

    public Exception? RoundError { get; set; }

    public int RoundFailuresLeft { get; set; }

    public bool ReplayAlwaysFails { get; set; }

    public int ReplayAttempts { get; private set; }

    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_lock)
            {
                return _calls.ToList();
            }
        }
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        await InitBlock.WaitAsync(ct);
        lock (_lock)
        {
            InitCalls++;
            if (InitFailuresLeft > 0)
            {
                InitFailuresLeft--;
                throw new InvalidOperationException("no database");
            }
        }
    }

    public Task<long> OpenMapAsync(string mapName, DateTimeOffset startedAt, CancellationToken ct)
    {
        var id = Next();
        Record($"OpenMap {mapName} -> {id}");
        return Task.FromResult(id);
    }

    public Task CloseMapAsync(long mapId, DateTimeOffset endedAt, CancellationToken ct)
    {
        Record($"CloseMap {mapId}");
        return Task.CompletedTask;
    }

    public Task<long> OpenSessionAsync(long mapId, ulong steamId, string name, DateTimeOffset connectedAt, CancellationToken ct)
    {
        var id = Next();
        Record($"OpenSession {steamId} map {mapId} -> {id}");
        return Task.FromResult(id);
    }

    public Task CloseSessionAsync(long? sessionId, long mapId, ulong steamId, DateTimeOffset disconnectedAt, int? reason, Playtime playtime,
        SessionActivity activity, CancellationToken ct)
    {
        var ping = activity.PingAvg is { } average ? $" ping {average}" : string.Empty;
        Record($"CloseSession {steamId} session {sessionId?.ToString() ?? "none"} map {mapId}{ping}");
        return Task.CompletedTask;
    }

    public Task<long> WriteRoundAsync(long mapId, RoundSummary round, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (RoundFailuresLeft > 0)
            {
                RoundFailuresLeft--;
                throw RoundError ?? new InvalidOperationException("database down");
            }
        }
        Record($"Round {round.Record.Context.RoundNumber} map {mapId}");
        return Task.FromResult(Next());
    }

    public Task<int> WriteReplayAsync(long roundId, ReplayRound replay, IReadOnlyList<ReplayClaim> claims, ReplayCaps caps, DateTimeOffset at, CancellationToken ct)
    {
        if (ReplayAlwaysFails)
        {
            lock (_lock)
            {
                ReplayAttempts++;
            }
            throw new InvalidOperationException("binlog_format=STATEMENT");
        }
        Record($"Replay round {roundId} claims {claims.Count}");
        return Task.FromResult(claims.Count);
    }

    public Task SetCountryAsync(long? sessionId, ulong steamId, string country, CancellationToken ct)
    {
        Record($"Country {steamId} {country} session {sessionId?.ToString() ?? "none"}");
        return Task.CompletedTask;
    }

    public Task WritePresenceAsync(PresenceSnapshot snapshot, CancellationToken ct)
    {
        Record($"Presence {snapshot.MapName} {snapshot.Humans}/{snapshot.Bots}/{snapshot.Queued}");
        return Task.CompletedTask;
    }

    public Task WriteServerEventsAsync(IReadOnlyList<ServerEvent> serverEvents, CancellationToken ct)
    {
        Record("ServerEvents " + string.Join(", ", serverEvents.Select(e => $"{e.Type} {e.Value} x{e.Occurrences}")));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<ulong, int>> LoadEloAsync(IReadOnlyCollection<ulong> steamIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<ulong, int>>(new Dictionary<ulong, int>());

    public Task<int> PurgeRawAsync(DateTimeOffset olderThan, int batchSize, CancellationToken ct)
    {
        Record($"Purge {batchSize}");
        return Task.FromResult(0);
    }

    private long Next() => Interlocked.Increment(ref _nextId) - 1;

    private void Record(string call)
    {
        lock (_lock)
        {
            _calls.Add(call);
        }
    }
}
