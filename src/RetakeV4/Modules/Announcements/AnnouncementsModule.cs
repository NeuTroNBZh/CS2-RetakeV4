using System.Globalization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RetakeV4.Configuration;
using RetakeV4.Domain.Announcements;
using RetakeV4.Domain.Common;
using RetakeV4.Localization;

namespace RetakeV4.Modules.Announcements;

// Server messages from announcements.json: one every IntervalSeconds (map list first), a welcome once per session, and
// warnings before the daily restarts of the host.
public sealed class AnnouncementsModule : IRetakeModule
{
    private const float RestartCheckSeconds = 5f;

    private AnnouncementsConfig _config = new();
    private ModuleContext? _context;
    private AnnouncementPicker _picker = AnnouncementPicker.Create(Array.Empty<string>(), new Dictionary<string, IReadOnlyList<string>>());
    private WelcomeTracker _welcomes = WelcomeTracker.Empty;
    private RestartSchedule _restarts = RestartSchedule.Empty;
    private DateTimeOffset _restartCheckedAt;

    public string Name => "Announcements";

    public IReadOnlyList<string> DependsOn { get; } = new[] { "Core" };

    public ModuleConfig LoadConfig(JsonConfigStore store, ILogger logger)
    {
        var result = store.Load("announcements.json", new AnnouncementsConfig(), new AnnouncementsConfigValidator());
        ConfigLogging.Report(logger, result.Issues);
        _config = result.Config;
        return _config;
    }

    public void Load(ModuleContext context)
    {
        _context = context;
        _picker = AnnouncementPicker.Create(_config.Messages, _config.MapMessages);
        if (!_picker.IsEmpty)
        {
            context.Hooks.RepeatTimer("announce", _config.IntervalSeconds, Announce);
        }
        _restarts = new RestartSchedule(
            _config.RestartTimesUtc.Select(t => TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture)).ToList(),
            _config.RestartWarningMinutes);
        if (!_restarts.IsEmpty)
        {
            _restartCheckedAt = DateTimeOffset.UtcNow;
            context.Hooks.RepeatTimer("restart_warning", RestartCheckSeconds, WarnRestart);
        }
        if (!string.IsNullOrWhiteSpace(_config.Welcome))
        {
            context.Hooks.OnEvent<EventPlayerTeam>("welcome", e => Welcome(e.Userid, e.Team));
            context.Hooks.OnEvent<EventPlayerDisconnect>("welcome_reset", e =>
            {
                if (e.Userid is { IsValid: true } player)
                {
                    _welcomes = _welcomes.Left(player.SteamID);
                }
            });
        }
    }

    public void Unload() => _context = null;

    private void Announce()
    {
        if (_context is not { } context)
        {
            return;
        }
        var (next, message) = _picker.Pick(Server.MapName, SystemRandom.Shared);
        _picker = next;
        if (message is not null)
        {
            context.Text.ChatContentAll(message);
        }
    }

    private void WarnRestart()
    {
        var now = DateTimeOffset.UtcNow;
        var due = _restarts.DueWarning(_restartCheckedAt, now);
        _restartCheckedAt = now;
        if (due is { } minutes)
        {
            _context?.Text.ChatAll("announcements.restart.soon", minutes);
        }
    }

    private void Welcome(CCSPlayerController? player, int team)
    {
        if (_context is not { } context || team == 0 || player is not { IsValid: true, IsBot: false })
        {
            return;
        }
        var (next, greet) = _welcomes.Joined(player.SteamID);
        _welcomes = next;
        if (greet)
        {
            context.Text.ChatContent(player, _config.Welcome, ChatPrefix.Help);
        }
    }
}
