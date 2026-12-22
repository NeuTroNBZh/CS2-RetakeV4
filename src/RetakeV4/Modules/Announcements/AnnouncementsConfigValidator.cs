using RetakeV4.Configuration;
using RetakeV4.Domain.Announcements;

namespace RetakeV4.Modules.Announcements;

public sealed class AnnouncementsConfigValidator : IConfigValidator<AnnouncementsConfig>
{
    public const int MinIntervalSeconds = 30;
    public const int MaxMessageLength = 512;

    public ValidationResult<AnnouncementsConfig> Validate(AnnouncementsConfig config, AnnouncementsConfig defaults, string file)
    {
        var issues = new List<ConfigIssue>();
        var interval = config.IntervalSeconds;
        if (interval < MinIntervalSeconds)
        {
            issues.Add(new ConfigIssue(file, nameof(config.IntervalSeconds), $"must be at least {MinIntervalSeconds}; using {defaults.IntervalSeconds}"));
            interval = defaults.IntervalSeconds;
        }
        var messages = Keep(config.Messages, nameof(config.Messages), file, issues);
        var maps = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (map, list) in config.MapMessages ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            var key = map.Trim().ToLowerInvariant();
            var kept = Keep(list, $"{nameof(config.MapMessages)}.{map}", file, issues);
            if (maps.TryGetValue(key, out var existing))
            {
                issues.Add(new ConfigIssue(file, $"{nameof(config.MapMessages)}.{map}", $"map '{key}' is listed twice; messages merged"));
                kept = existing.Concat(kept).ToList();
            }
            maps[key] = kept;
        }
        var welcome = config.Welcome ?? string.Empty;
        if (welcome.Length > MaxMessageLength)
        {
            issues.Add(new ConfigIssue(file, nameof(config.Welcome), $"longer than {MaxMessageLength} characters; ignored"));
            welcome = string.Empty;
        }
        return new ValidationResult<AnnouncementsConfig>(
            config with
            {
                IntervalSeconds = interval,
                Messages = messages,
                MapMessages = maps,
                Welcome = welcome,
                RestartTimesUtc = KeepTimes(config.RestartTimesUtc, file, issues),
                RestartWarningMinutes = KeepWarnings(config.RestartWarningMinutes, defaults, file, issues),
            },
            issues);
    }

    private static IReadOnlyList<string> KeepTimes(IReadOnlyList<string>? times, string file, List<ConfigIssue> issues)
    {
        var kept = new List<string>();
        foreach (var time in times ?? Array.Empty<string>())
        {
            if (!RestartSchedule.TryParseTime(time, out _))
            {
                issues.Add(new ConfigIssue(file, nameof(AnnouncementsConfig.RestartTimesUtc), $"'{time}' is not a HH:mm time; ignored"));
                continue;
            }
            kept.Add(time.Trim());
        }
        return kept;
    }

    private static IReadOnlyList<int> KeepWarnings(IReadOnlyList<int>? minutes, AnnouncementsConfig defaults, string file, List<ConfigIssue> issues)
    {
        var kept = new List<int>();
        foreach (var value in minutes ?? defaults.RestartWarningMinutes)
        {
            if (value is < RestartSchedule.MinWarningMinutes or > RestartSchedule.MaxWarningMinutes)
            {
                issues.Add(new ConfigIssue(file, nameof(AnnouncementsConfig.RestartWarningMinutes),
                    $"{value} must be between {RestartSchedule.MinWarningMinutes} and {RestartSchedule.MaxWarningMinutes}; ignored"));
                continue;
            }
            kept.Add(value);
        }
        return kept;
    }

    private static IReadOnlyList<string> Keep(IReadOnlyList<string>? messages, string key, string file, List<ConfigIssue> issues)
    {
        var kept = new List<string>();
        foreach (var message in messages ?? Array.Empty<string>())
        {
            if (message is { Length: > MaxMessageLength })
            {
                issues.Add(new ConfigIssue(file, key, $"a message is longer than {MaxMessageLength} characters; ignored"));
                continue;
            }
            if (!string.IsNullOrWhiteSpace(message))
            {
                kept.Add(message);
            }
        }
        return kept;
    }
}
