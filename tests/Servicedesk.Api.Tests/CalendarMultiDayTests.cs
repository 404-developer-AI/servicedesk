using System.Text.Json.Nodes;
using Servicedesk.Infrastructure.Calendar;
using Servicedesk.Infrastructure.Forms;
using Xunit;

namespace Servicedesk.Api.Tests;

/// v0.1.68 — multi-day Outlook appointments: the template's Outlook block
/// maps extra days (each its own start + end field); every complete day is
/// its own appointment per technician, or its own Teams meeting. Pure.
public sealed class CalendarMultiDayTests
{
    private static FormField F(string type, string label) => new() { Id = Guid.NewGuid(), Type = type, Label = label };

    private sealed record Setup(FormDefinition Def, FormOutlookMapping Map, FormField Start, FormField End,
        FormField Start2, FormField Dur2, FormField Techs);

    private static Setup Build()
    {
        var title = F(FormFieldType.ShortText, "Title");
        var start = F(FormFieldType.DateTime, "Start");
        var end = F(FormFieldType.DateTime, "End");
        var start2 = F(FormFieldType.DateTime, "Day 2 start");
        var dur2 = F(FormFieldType.Duration, "Day 2 duration");
        dur2.DurationFrom = start2.Id;
        var techs = F(FormFieldType.Agent, "Technicians");
        techs.Multiple = true;
        var def = new FormDefinition { Fields = { title, start, end, start2, dur2, techs } };
        Assert.Null(FormTemplateValidator.ValidateAndNormalize(def, 60));
        var map = new FormOutlookMapping
        {
            Enabled = true, TitleFieldId = title.Id, StartFieldId = start.Id, EndFieldId = end.Id, TechniciansFieldId = techs.Id,
            ExtraDays = new() { new FormOutlookDay { StartFieldId = start2.Id, EndFieldId = dur2.Id } },
        };
        return new Setup(def, map, start, end, start2, dur2, techs);
    }

    private static readonly CalendarFormContext Ctx = new() { FormName = "Plan", TicketNumber = 42 };

    private static JsonObject Answers(Setup s, bool withDay2, params Guid[] techIds)
    {
        var a = new JsonObject
        {
            [s.Start.Id.ToString()] = "2030-12-02T08:00:00Z",
            [s.End.Id.ToString()] = "2030-12-02T16:00:00Z",
            [s.Techs.Id.ToString()] = new JsonArray(techIds.Select(id => (JsonNode)new JsonObject { ["id"] = id.ToString(), ["name"] = "T" }).ToArray()),
        };
        if (withDay2)
        {
            a[s.Start2.Id.ToString()] = "2030-12-03T08:00:00Z";
            a[s.Dur2.Id.ToString()] = 240;
        }
        return a;
    }

    [Fact]
    public void Extra_days_are_validated_like_the_first_day()
    {
        var s = Build();
        Assert.Null(s.Map.Validate(s.Def));

        // Half a day in the block.
        s.Map.ExtraDays![0].EndFieldId = null;
        Assert.NotNull(s.Map.Validate(s.Def));

        // A field may feed one property only, also across days.
        s.Map.ExtraDays[0] = new FormOutlookDay { StartFieldId = s.Start.Id, EndFieldId = s.Dur2.Id };
        Assert.NotNull(s.Map.Validate(s.Def));

        // A duration must count from its own day's start.
        s.Map.ExtraDays[0] = new FormOutlookDay { StartFieldId = s.End.Id, EndFieldId = s.Dur2.Id };
        s.Map.EndFieldId = null;
        s.Map.Enabled = false;
        Assert.NotNull(s.Map.Validate(s.Def));

        // Never more than the cap.
        var many = Build();
        many.Map.ExtraDays = Enumerable.Range(0, FormOutlookMapping.MaxExtraDays + 1)
            .Select(_ => new FormOutlookDay { StartFieldId = many.Start2.Id, EndFieldId = many.Dur2.Id }).ToList();
        Assert.NotNull(many.Map.Validate(many.Def));
    }

    [Fact]
    public void Every_complete_day_is_its_own_event_per_technician()
    {
        var s = Build();
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var appt = CalendarSyncService.Read(s.Map, s.Def, Answers(s, true, a, b), Ctx)!;
        Assert.Equal(2, appt.Days.Count);
        Assert.Equal(new CalendarDay(1, new DateTime(2030, 12, 3, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 12, 3, 12, 0, 0, DateTimeKind.Utc)),
            appt.Days[1]);

        var plan = CalendarSyncService.Plan(appt);
        Assert.Equal(4, plan.Count);
        Assert.Equal(new[] { (a, 0), (b, 0), (a, 1), (b, 1) }, plan.Select(p => (p.UserId, p.Slot)));
    }

    [Fact]
    public void An_empty_extra_day_is_not_planned_and_a_snapshot_without_its_fields_is_one_day()
    {
        var s = Build();
        var t = Guid.NewGuid();
        Assert.Single(CalendarSyncService.Read(s.Map, s.Def, Answers(s, false, t), Ctx)!.Days);

        // A form filled before the template got its extra day.
        var old = new FormDefinition { Fields = s.Def.Fields.Where(f => f.Id != s.Start2.Id && f.Id != s.Dur2.Id).ToList() };
        Assert.Single(s.Map.ReadDays(old, Answers(s, true, t)));
    }

    [Fact]
    public void A_teams_meeting_is_one_meeting_per_day_held_by_the_organizer()
    {
        var s = Build();
        var teams = F(FormFieldType.Checkbox, "Teams");
        s.Def.Fields.Add(teams);
        s.Map.TeamsFieldId = teams.Id;
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var answers = Answers(s, true, a, b);
        answers[teams.Id.ToString()] = true;
        var plan = CalendarSyncService.Plan(CalendarSyncService.Read(s.Map, s.Def, answers, Ctx));
        Assert.Equal(new[] { (a, 0, true), (a, 1, true) }, plan.Select(p => (p.UserId, p.Slot, p.IsTeams)));
    }

    [Fact]
    public void Without_a_complete_first_day_nothing_is_planned()
    {
        var s = Build();
        var answers = Answers(s, true, Guid.NewGuid());
        answers.Remove(s.End.Id.ToString());
        Assert.Null(CalendarSyncService.Read(s.Map, s.Def, answers, Ctx));
    }

    [Fact]
    public void Each_day_names_the_whole_series_in_the_server_zone()
    {
        var days = new[]
        {
            new CalendarDay(0, new DateTime(2030, 12, 2, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 12, 2, 16, 0, 0, DateTimeKind.Utc)),
            new CalendarDay(1, new DateTime(2030, 12, 3, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 12, 3, 12, 0, 0, DateTimeKind.Utc)),
        };
        Assert.Equal("Day 2 of 2 — Mon 02/12 08:00–16:00, Tue 03/12 08:00–12:00",
            CalendarSyncService.MultiDayLine(days, days[1], TimeZoneInfo.Utc));
    }
}
