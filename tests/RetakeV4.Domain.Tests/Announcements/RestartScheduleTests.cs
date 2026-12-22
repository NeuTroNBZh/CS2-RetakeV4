using RetakeV4.Domain.Announcements;

namespace RetakeV4.Domain.Tests.Announcements;

public class RestartScheduleTests
{
    private static readonly RestartSchedule Schedule = new(new[] { new TimeOnly(5, 0), new TimeOnly(13, 0) }, new[] { 10, 5, 1 });

    private static DateTimeOffset At(int hour, int minute, int second = 0, int day = 23) =>
        new(2026, 12, day, hour, minute, second, TimeSpan.Zero);

    [Theory]
    [InlineData(4, 50, 10)]
    [InlineData(4, 55, 5)]
    [InlineData(4, 59, 1)]
    [InlineData(12, 50, 10)]
    public void Warning_IsDue_WhenItsMomentIsCrossed(int hour, int minute, int expected) =>
        Assert.Equal(expected, Schedule.DueWarning(At(hour, minute).AddSeconds(-1), At(hour, minute)));

    [Fact]
    public void Warning_IsSentOnce_WithContiguousChecks()
    {
        var sent = new List<int>();
        for (var t = At(4, 0); t < At(6, 0); t = t.AddSeconds(5))
        {
            if (Schedule.DueWarning(t, t.AddSeconds(5)) is { } minutes)
            {
                sent.Add(minutes);
            }
        }
        Assert.Equal(new[] { 10, 5, 1 }, sent);
    }

    [Fact]
    public void Midnight_IsCrossed()
    {
        var schedule = new RestartSchedule(new[] { new TimeOnly(0, 2) }, new[] { 5 });
        Assert.Equal(5, schedule.DueWarning(At(23, 56, 58), At(23, 57, 3)));
    }

    [Fact]
    public void AfterAStall_OnlyTheMostUrgentWarningIsKept() =>
        Assert.Equal(1, Schedule.DueWarning(At(4, 45), At(4, 59, 30)));

    [Fact]
    public void AfterTheRestartTime_NothingIsAnnounced() =>
        Assert.Null(Schedule.DueWarning(At(4, 45), At(5, 0)));

    [Fact]
    public void ClockGoingBack_AnnouncesNothing() =>
        Assert.Null(Schedule.DueWarning(At(4, 59), At(4, 49)));

    [Fact]
    public void OtherOffset_IsConvertedToUtc()
    {
        var now = new DateTimeOffset(2026, 12, 23, 5, 50, 0, TimeSpan.FromHours(1));
        Assert.Equal(10, Schedule.DueWarning(now.AddSeconds(-5), now));
    }

    [Fact]
    public void Empty_NeverAnnounces()
    {
        Assert.True(RestartSchedule.Empty.IsEmpty);
        Assert.Null(RestartSchedule.Empty.DueWarning(At(4, 0), At(5, 0)));
    }

    [Theory]
    [InlineData("05:00", true)]
    [InlineData(" 13:30 ", true)]
    [InlineData("5h", false)]
    [InlineData("24:00", false)]
    [InlineData(null, false)]
    public void Times_AreStrict(string? text, bool valid) =>
        Assert.Equal(valid, RestartSchedule.TryParseTime(text, out _));
}
