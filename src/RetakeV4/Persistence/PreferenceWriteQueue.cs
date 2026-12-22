using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using RetakeV4.Domain.Preferences;

namespace RetakeV4.Persistence;

// Writes refused by an unavailable store are kept (latest choice per key) and retried until the store accepts them.
public sealed class PreferenceWriteQueue : IAsyncDisposable
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(5);

    private readonly Channel<Write> _channel =
        Channel.CreateUnbounded<Write>(new UnboundedChannelOptions { SingleReader = true });
    private readonly IPreferenceRepository _store;
    private readonly ILogger _logger;
    private readonly TimeSpan _retryDelay;
    // Worker only, at most one write per key, oldest first.
    private readonly List<Write> _waiting = new();
    private readonly Task _worker;

    public PreferenceWriteQueue(IPreferenceRepository store, ILogger logger, TimeSpan? retryDelay = null)
    {
        _store = store;
        _logger = logger;
        _retryDelay = retryDelay ?? DefaultRetryDelay;
        _worker = Task.Run(RunAsync);
    }

    // written runs once the write is settled: saved, or dropped after an error that a retry would not fix.
    public void Enqueue(StoredPreference preference, Action? written = null) => _channel.Writer.TryWrite(new Write(preference, written));

    public async ValueTask DisposeAsync()
    {
        _channel.Writer.TryComplete();
        await Task.WhenAny(_worker, Task.Delay(DrainTimeout)).ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        var reader = _channel.Reader;
        var readable = reader.WaitToReadAsync().AsTask();
        while (true)
        {
            if (_waiting.Count == 0)
            {
                await readable.ConfigureAwait(false);
            }
            else
            {
                await Task.WhenAny(readable, Task.Delay(_retryDelay)).ConfigureAwait(false);
            }
            var closed = false;
            if (readable.IsCompleted)
            {
                closed = !await readable.ConfigureAwait(false);
                while (reader.TryRead(out var write))
                {
                    await SaveOrKeepAsync(write).ConfigureAwait(false);
                }
                readable = closed ? readable : reader.WaitToReadAsync().AsTask();
            }
            await RetryWaitingAsync().ConfigureAwait(false);
            if (closed)
            {
                ReportLost();
                return;
            }
        }
    }

    private async Task SaveOrKeepAsync(Write write)
    {
        var index = _waiting.FindIndex(w => w.Preference.Key == write.Preference.Key);
        if (index >= 0)
        {
            _waiting[index] = _waiting[index].ReplacedBy(write);
        }
        else if (!await TrySaveAsync(write).ConfigureAwait(false))
        {
            _waiting.Add(write);
        }
    }

    private async Task RetryWaitingAsync()
    {
        for (var left = _waiting.Count; left > 0; left--)
        {
            var write = _waiting[0];
            _waiting.RemoveAt(0);
            if (!await TrySaveAsync(write).ConfigureAwait(false))
            {
                // To the back: a write that keeps failing never blocks the others.
                _waiting.Add(write);
                return;
            }
        }
    }

    // False when the store is unavailable.
    private async Task<bool> TrySaveAsync(Write write)
    {
        try
        {
            if (!await _store.UpsertAsync(write.Preference, CancellationToken.None).ConfigureAwait(false))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not save a preference for {SteamId}", write.Preference.Key.SteamId);
        }
        write.Written?.Invoke();
        return true;
    }

    private void ReportLost()
    {
        if (_waiting.Count > 0)
        {
            _logger.LogWarning("{Count} preference(s) lost: the database was still unavailable when the plugin stopped", _waiting.Count);
        }
    }

    private sealed record Write(StoredPreference Preference, Action? Written)
    {
        public Write ReplacedBy(Write newer) => new(
            newer.Preference with { Fields = Preference.Fields | newer.Preference.Fields }, Written + newer.Written);
    }
}
