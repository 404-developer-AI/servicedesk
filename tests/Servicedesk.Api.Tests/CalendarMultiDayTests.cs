using System.Text.Json.Nodes;
using Servicedesk.Infrastructure.Calendar;
using Servicedesk.Infrastructure.Forms;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Multi-day Outlook appointments: one day by default; the agent adds extra
/// days (v0.1.69 "Extra days" field, each its own start + duration, up to
/// the field's maximum). Every day is its own appointment per technician,
/// or its own Teams meeting. Pure.
public sealed class CalendarMultiDayTests
{
    private static readonly FormRuntimeSettings Limits = new(
        Enabled: true, MaxFieldsPerTemplate: 60, MaxArticleRows: 3, MaxArticleQuantity: 1000,
        LongTextMaxLength: 200, MaxPerTicket: 50);

    private static FormField F(string type, string label) => new() { Id = Guid.NewGuid(), Type = type, Label = label };

    private sealed record Setup(FormDefinition Def, FormOutlookMapping Map, FormField Start, FormField End,
        FormField Days, FormField Techs);

    private static Setup Build(int? maxRows = null)
    {
        var title = F(FormFieldType.ShortText, "Title");
        var start = F(FormFieldType.DateTime, "Start");
        var end = F(FormFieldType.DateTime, "End");
        var days = F(FormFieldType.AppointmentDays, "Extra days");
        days.MaxRows = maxRows;
        var techs = F(FormFieldType.Agent, "Technicians");
        techs.Multiple = true;
        var def = new FormDefinition { Fields = { title, start, end, days, techs } };
        Assert.Null(FormTemplateValidator.ValidateAndNormalize(def, 60));
        var map = new FormOutlookMapping
        {
            Enabled = true, TitleFieldId = title.Id, StartFieldId = start.Id, EndFieldId = end.Id,
            TechniciansFieldId = techs.Id, ExtraDaysFieldId = days.Id,
        };
        return new Setup(def, map, start, end, days, techs);
    }

    private static readonly CalendarFormContext Ctx = new() { FormName = "Plan", TicketNumber = 42 };

    private static JsonArray Day(string start, int minutes) => new(new JsonObject { ["start"] = start, ["minutes"] = minutes });

    private static JsonObject Answers(Setup s, JsonArray? extra, params Guid[] techIds)
    {
        var a = new JsonObject
        {
            [s.Start.Id.ToString()] = "2030-12-02T08:00:00Z",
            [s.End.Id.ToString()] = "2030-12-02T16:00:00Z",
            [s.Techs.Id.ToString()] = new JsonArray(techIds.Select(id => (JsonNode)new JsonObject { ["id"] = id.ToString(), ["name"] = "T" }).ToArray()),
        };
        if (extra is not null) a[s.Days.Id.ToString()] = extra;
        return a;
    }

    [Fact]
    public void The_field_allows_up_to_five_days_by_default_and_the_template_can_lower_it()
    {
        Assert.Equal(FormLimits.AppointmentDaysMax, Build().Days.MaxRows);
        Assert.Equal(1, Build(maxRows: 1).Days.MaxRows);
        Assert.Equal(FormLimits.AppointmentDaysMax, Build(maxRows: 40).Days.MaxRows);
        Assert.Null(Build().Start.MaxRows); // other types never keep it
    }

    [Fact]
    public void Extra_days_are_parsed_stored_and_capped()
    {
        var s = Build(maxRows: 2);
        var parsed = FormAnswerValidator.Parse(s.Def, new JsonObject
        {
            [s.Days.Id.ToString()] = new JsonArray(
                new JsonObject { ["start"] = "2030-12-03T08:00:00Z", ["minutes"] = 240 },
                new JsonObject { ["start"] = "2030-12-04T08:00:00Z", ["minutes"] = 60 }),
        }, Limits);
        var v = Assert.IsType<FormAppointmentDays.Value>(parsed.Values[s.Days.Id]);
        Assert.Equal(2, v.Days.Count);
        Assert.Equal(240, ((JsonArray)FormAppointmentDays.ToJson(v))[0]!["minutes"]!.GetValue<int>());

        // An empty list is "no extra days".
        Assert.False(FormAnswerValidator.Parse(s.Def, new JsonObject { [s.Days.Id.ToString()] = new JsonArray() }, Limits)
            .Values.ContainsKey(s.Days.Id));

        // Half a day, a zero duration, or one day too many is refused.
        Assert.Throws<FormAnswerException>(() => FormAnswerValidator.Parse(s.Def,
            new JsonObject { [s.Days.Id.ToString()] = new JsonArray(new JsonObject { ["start"] = "2030-12-03T08:00:00Z" }) }, Limits));
        Assert.Throws<FormAnswerException>(() => FormAnswerValidator.Parse(s.Def,
            new JsonObject { [s.Days.Id.ToString()] = Day("2030-12-03T08:00:00Z", 0) }, Limits));
        var three = new JsonArray(Enumerable.Range(3, 3).Select(d =>
            (JsonNode)new JsonObject { ["start"] = $"2030-12-0{d}T08:00:00Z", ["minutes"] = 60 }).ToArray());
        Assert.Throws<FormAnswerException>(() => FormAnswerValidator.Parse(s.Def, new JsonObject { [s.Days.Id.ToString()] = three }, Limits));
    }

    [Fact]
    public void The_mapping_takes_an_extra_days_field_only()
    {
        var s = Build();
        Assert.Null(s.Map.Validate(s.Def));
        s.Map.ExtraDaysFieldId = s.Start.Id;
        Assert.NotNull(s.Map.Validate(s.Def));
    }

    [Fact]
    public void Every_day_is_its_own_event_per_technician()
    {
        var s = Build();
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var appt = CalendarSyncService.Read(s.Map, s.Def, Answers(s, Day("2030-12-03T08:00:00Z", 240), a, b), Ctx)!;
        Assert.Equal(2, appt.Days.Count);
        Assert.Equal(new CalendarDay(1, new DateTime(2030, 12, 3, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 12, 3, 12, 0, 0, DateTimeKind.Utc)),
            appt.Days[1]);

        var plan = CalendarSyncService.Plan(appt);
        Assert.Equal(new[] { (a, 0), (b, 0), (a, 1), (b, 1) }, plan.Select(p => (p.UserId, p.Slot)));
    }

    [Fact]
    public void Without_extra_days_it_is_one_day_and_an_older_snapshot_stays_one_day()
    {
        var s = Build();
        var t = Guid.NewGuid();
        Assert.Single(CalendarSyncService.Read(s.Map, s.Def, Answers(s, null, t), Ctx)!.Days);

        var old = new FormDefinition { Fields = s.Def.Fields.Where(f => f.Id != s.Days.Id).ToList() };
        Assert.Single(s.Map.ReadDays(old, Answers(s, Day("2030-12-03T08:00:00Z", 60), t)));
    }

    [Fact]
    public void A_teams_meeting_is_one_meeting_per_day_held_by_the_organizer()
    {
        var s = Build();
        var teams = F(FormFieldType.Checkbox, "Teams");
        s.Def.Fields.Add(teams);
        s.Map.TeamsFieldId = teams.Id;
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var answers = Answers(s, Day("2030-12-03T08:00:00Z", 60), a, b);
        answers[teams.Id.ToString()] = true;
        var plan = CalendarSyncService.Plan(CalendarSyncService.Read(s.Map, s.Def, answers, Ctx));
        Assert.Equal(new[] { (a, 0, true), (a, 1, true) }, plan.Select(p => (p.UserId, p.Slot, p.IsTeams)));
    }

    [Fact]
    public void Without_a_complete_first_day_nothing_is_planned()
    {
        var s = Build();
        var answers = Answers(s, Day("2030-12-03T08:00:00Z", 60), Guid.NewGuid());
        answers.Remove(s.End.Id.ToString());
        Assert.Null(CalendarSyncService.Read(s.Map, s.Def, answers, Ctx));
    }

    [Fact]
    public void The_note_and_each_appointment_name_the_days()
    {
        var s = Build();
        Assert.Equal("Day 2: 03/12 08:00 (4:00)", FormAppointmentDays.Display(Day("2030-12-03T08:00:00Z", 240),
            dt => dt.UtcDateTime.ToString("dd/MM HH:mm", global::System.Globalization.CultureInfo.InvariantCulture)));

        var days = new[]
        {
            new CalendarDay(0, new DateTime(2030, 12, 2, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 12, 2, 16, 0, 0, DateTimeKind.Utc)),
            new CalendarDay(1, new DateTime(2030, 12, 3, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 12, 3, 12, 0, 0, DateTimeKind.Utc)),
        };
        Assert.Equal("Day 2 of 2 — Mon 02/12 08:00–16:00, Tue 03/12 08:00–12:00",
            CalendarSyncService.MultiDayLine(days, days[1], TimeZoneInfo.Utc));
    }
}
