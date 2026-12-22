using System.Globalization;

namespace RetakeV4.Domain.Announcements;

// Daily server restarts done by the host: this only decides when players are warned. Times are UTC because hosts repeat a
// task every 24 hours, so a local time would drift from the real restart at each daylight saving change.
public sealed record RestartSchedule(IReadOnlyList<TimeOnly> TimesUtc, IReadOnlyList<int> WarningMinutes)
{
    public const int MinWarningMinutes = 1;
    public const int MaxWarningMinutes = 60;

    public static RestartSchedule Empty { get; } = new(Array.Empty<TimeOnly>(), Array.Empty<int>());

    public bool IsEmpty => TimesUtc.Count == 0 || WarningMinutes.Count == 0;

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    // Minutes left to announce for a warning reached in ]previous, now], else null. After a stall only the most urgent
    // warning is kept, and none once the restart time is reached.
    public int? DueWarning(DateTimeOffset previous, DateTimeOffset now)
    {
        if (now <= previous)
        {
            return null;
        }
        int? due = null;
        foreach (var time in TimesUtc)
        {
            var restart = NextRestart(time, now);
            foreach (var minutes in WarningMinutes)
            {
                var at = restart - TimeSpan.FromMinutes(minutes);
                if (at > previous && at <= now && (due is null || minutes < due))
                {
                    due = minutes;
                }
            }
        }
        return due;
    }

    private static DateTimeOffset NextRestart(TimeOnly time, DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        var today = new DateTimeOffset(DateOnly.FromDateTime(utc).ToDateTime(time, DateTimeKind.Utc));
        return today > now ? today : today.AddDays(1);
    }
}
