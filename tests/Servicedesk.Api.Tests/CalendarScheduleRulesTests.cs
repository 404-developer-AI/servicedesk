using Servicedesk.Infrastructure.Calendar;
using Servicedesk.Infrastructure.Calendar.Schedules;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Pure rules of calendar schedules: local wall-clock times per day across
/// DST, the weekday mask, the week diff that decides what a save does in
/// Outlook, and the Microsoft 365 sign-in check on writes.
public sealed class CalendarScheduleRulesTests
{
    private static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    [Fact]
    public void Same_wall_clock_time_on_both_sides_of_the_spring_change()
    {
        // 2026-03-29 the clocks go forward: 08:30 is 07:30Z before, 06:30Z after.
        Assert.Equal(new DateTime(2026, 3, 28, 7, 30, 0, DateTimeKind.Utc), ScheduleTime.ToUtc(new DateOnly(2026, 3, 28), 510, Brussels));
        Assert.Equal(new DateTime(2026, 3, 30, 6, 30, 0, DateTimeKind.Utc), ScheduleTime.ToUtc(new DateOnly(2026, 3, 30), 510, Brussels));
    }

    [Fact]
    public void Same_wall_clock_time_on_both_sides_of_the_autumn_change()
    {
        // 2026-10-25 the clocks go back.
        Assert.Equal(new DateTime(2026, 10, 23, 6, 30, 0, DateTimeKind.Utc), ScheduleTime.ToUtc(new DateOnly(2026, 10, 23), 510, Brussels));
        Assert.Equal(new DateTime(2026, 10, 26, 7, 30, 0, DateTimeKind.Utc), ScheduleTime.ToUtc(new DateOnly(2026, 10, 26), 510, Brussels));
    }

    [Fact]
    public void A_time_in_the_skipped_hour_moves_to_the_first_valid_minute()
    {
        // 02:30 does not exist on 2026-03-29 → 03:00 local = 01:00Z.
        Assert.Equal(new DateTime(2026, 3, 29, 1, 0, 0, DateTimeKind.Utc), ScheduleTime.ToUtc(new DateOnly(2026, 3, 29), 150, Brussels));
    }

    [Fact]
    public void Local_minute_round_trips_and_midnight_end_reads_as_1440()
    {
        var day = new DateOnly(2026, 12, 7);
        Assert.Equal(510, ScheduleTime.LocalMinute(ScheduleTime.ToUtc(day, 510, Brussels), day, Brussels));
        Assert.Equal(1440, ScheduleTime.LocalMinute(ScheduleTime.ToUtc(day, 1440, Brussels), day, Brussels));
    }

    [Fact]
    public void Weekday_mask_and_week_start()
    {
        var monday = new DateOnly(2026, 12, 7);
        Assert.True(ScheduleTime.IsMonday(monday));
        Assert.Equal(monday, ScheduleTime.WeekStart(new DateOnly(2026, 12, 13)));
        Assert.Equal(5, ScheduleTime.Days(monday, ScheduleLimits.WorkWeek).Count);
        Assert.Equal(new[] { monday, monday.AddDays(6) }, ScheduleTime.Days(monday, 0b1000001));
        Assert.False(ScheduleTime.ValidMinutes(600, 600));
        Assert.False(ScheduleTime.ValidMinutes(600, 1441));
        Assert.True(ScheduleTime.ValidMinutes(0, 1440));
    }

    // ---- week diff -----------------------------------------------------------

    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid AgentA = Guid.NewGuid();
    private static readonly Guid AgentB = Guid.NewGuid();

    private static ScheduleAppointmentRow Row(int dayOffset, int hour, Guid? user = null) => new()
    {
        Id = Guid.NewGuid(), Day = new DateOnly(2026, 12, 7).AddDays(dayOffset), Title = "Monitoring",
        StartUtc = new DateTime(2026, 12, 7, hour, 0, 0, DateTimeKind.Utc).AddDays(dayOffset),
        EndUtc = new DateTime(2026, 12, 7, hour + 2, 0, 0, DateTimeKind.Utc).AddDays(dayOffset),
        BodyHtml = "<p>Check</p>", UserId = user, Version = 1,
    };

    private static PlannedAppointment Keep(ScheduleAppointmentRow r) =>
        new(r.Id, r.Day, 0, r.Title, r.StartUtc, r.EndUtc, r.BodyHtml, r.UserId);

    [Fact]
    public void Unchanged_week_changes_nothing()
    {
        var rows = new[] { Row(3, 8, AgentA), Row(4, 8) };
        var diff = ScheduleWeekDiff.Compute(rows, rows.Select(Keep).ToList(), Now);

        Assert.Null(diff.Error);
        Assert.Empty(diff.Inserts);
        Assert.Empty(diff.Deletes);
        Assert.All(diff.Updates, u => Assert.False(u.ContentChanged || u.UserChanged));
    }

    [Fact]
    public void Agent_and_time_changes_are_told_apart()
    {
        var a = Row(3, 8, AgentA);
        var b = Row(4, 8, AgentA);
        var desired = new[]
        {
            Keep(a) with { UserId = AgentB },
            Keep(b) with { StartUtc = b.StartUtc.AddMinutes(30) },
        };
        var diff = ScheduleWeekDiff.Compute(new[] { a, b }, desired, Now);

        Assert.Null(diff.Error);
        var ua = diff.Updates.Single(u => u.Existing.Id == a.Id);
        var ub = diff.Updates.Single(u => u.Existing.Id == b.Id);
        Assert.True(ua.UserChanged); Assert.False(ua.ContentChanged);
        Assert.True(ub.ContentChanged); Assert.False(ub.UserChanged);
    }

    [Fact]
    public void Removed_upcoming_appointment_is_deleted_and_new_one_inserted()
    {
        var gone = Row(3, 8, AgentA);
        var added = new PlannedAppointment(null, gone.Day, 1, "Extra", gone.StartUtc, gone.EndUtc, "", AgentB);
        var diff = ScheduleWeekDiff.Compute(new[] { gone }, new[] { added }, Now);

        Assert.Null(diff.Error);
        Assert.Equal(gone.Id, Assert.Single(diff.Deletes).Id);
        Assert.Same(added, Assert.Single(diff.Inserts));
    }

    [Fact]
    public void Ended_appointments_are_history()
    {
        var ended = Row(0, 8, AgentA); // Monday, before Now

        // An edit is ignored, not applied.
        var edited = ScheduleWeekDiff.Compute(new[] { ended }, new[] { Keep(ended) with { UserId = AgentB, Title = "Changed" } }, Now);
        Assert.Null(edited.Error);
        Assert.Empty(edited.Updates);

        // A removal is refused.
        Assert.NotNull(ScheduleWeekDiff.Compute(new[] { ended }, Array.Empty<PlannedAppointment>(), Now).Error);

        // A new appointment in the past is refused.
        var past = new PlannedAppointment(null, ended.Day, 0, "Late", ended.StartUtc, ended.EndUtc, "", null);
        Assert.NotNull(ScheduleWeekDiff.Compute(Array.Empty<ScheduleAppointmentRow>(), new[] { past }, Now).Error);
    }

    [Fact]
    public void Foreign_or_duplicate_ids_are_refused()
    {
        var a = Row(3, 8);
        Assert.NotNull(ScheduleWeekDiff.Compute(new[] { a }, new[] { Keep(Row(3, 8)) }, Now).Error);
        Assert.NotNull(ScheduleWeekDiff.Compute(new[] { a }, new[] { Keep(a), Keep(a) }, Now).Error);
    }

    [Theory]
    [InlineData("ext", true)]
    [InlineData("ext+pwd", false)]
    [InlineData("pwd", false)]
    [InlineData("pwd+mfa", false)]
    [InlineData(null, false)]
    public void Writes_need_a_microsoft_sign_in_while_calendar_sync_is_on(string? amr, bool expected)
        => Assert.Equal(expected, CalendarSyncService.IsMicrosoftSignIn(amr));
}
