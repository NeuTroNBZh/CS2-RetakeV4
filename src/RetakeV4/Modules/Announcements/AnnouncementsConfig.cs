using RetakeV4.Configuration;

namespace RetakeV4.Modules.Announcements;

public sealed record AnnouncementsConfig : ModuleConfig
{
    public AnnouncementsConfig() => Version = 1;

    public int IntervalSeconds { get; init; } = 420;

    public IReadOnlyList<string> Messages { get; init; } = Array.Empty<string>();

    public IReadOnlyDictionary<string, IReadOnlyList<string>> MapMessages { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    public string Welcome { get; init; } = string.Empty;

    // Daily restarts done by the host, "HH:mm" in UTC: players are warned, the plugin restarts nothing itself.
    public IReadOnlyList<string> RestartTimesUtc { get; init; } = Array.Empty<string>();

    public IReadOnlyList<int> RestartWarningMinutes { get; init; } = new[] { 10, 5, 1 };
}
