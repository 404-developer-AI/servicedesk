namespace Servicedesk.Infrastructure.Calendar.Schedules;

/// What saving a week does to its appointments, worked out without the
/// database so the rules are unit-tested:
/// - an appointment that has already ended is history: it is kept as it is
///   (an edit is ignored, a removal refused), and a new one cannot be
///   planned in the past;
/// - a removed appointment is deleted (its Outlook event cancelled);
/// - a content change (title, times, description) bumps its version so the
///   Outlook event is rewritten; an agent change moves the event from the
///   old agent's calendar to the new one.
public static class ScheduleWeekDiff
{
    public sealed record Update(PlannedAppointment Desired, ScheduleAppointmentRow Existing, bool ContentChanged, bool UserChanged);

    public sealed record Result(
        IReadOnlyList<PlannedAppointment> Inserts,
        IReadOnlyList<Update> Updates,
        IReadOnlyList<ScheduleAppointmentRow> Deletes,
        string? Error);

    public static Result Compute(IReadOnlyList<ScheduleAppointmentRow> existing, IReadOnlyList<PlannedAppointment> desired, DateTime nowUtc)
    {
        var byId = existing.ToDictionary(e => e.Id);
        var inserts = new List<PlannedAppointment>();
        var updates = new List<Update>();
        var seen = new HashSet<Guid>();

        foreach (var d in desired)
        {
            if (d.Id is not { } id)
            {
                if (d.EndUtc <= nowUtc)
                    return Fail($"\"{d.Title}\" on {d.Day:yyyy-MM-dd} has already ended and can't be planned any more.");
                inserts.Add(d);
                continue;
            }
            if (!byId.TryGetValue(id, out var e) || !seen.Add(id))
                return Fail("An appointment does not belong to this week. Reload the week and try again.");

            // Ended = history: kept exactly as it is, whatever the client sent
            // (the page shows it read-only; a re-sanitised body must not count
            // as an edit).
            if (e.EndUtc <= nowUtc) continue;

            var content = e.Title != d.Title || e.StartUtc != d.StartUtc || e.EndUtc != d.EndUtc || e.BodyHtml != d.BodyHtml;
            var user = e.UserId != d.UserId;
            if (content && d.EndUtc <= nowUtc)
                return Fail($"\"{d.Title}\" on {d.Day:yyyy-MM-dd} would end in the past.");
            updates.Add(new Update(d, e, content, user));
        }

        var deletes = existing.Where(e => !seen.Contains(e.Id)).ToList();
        if (deletes.FirstOrDefault(e => e.EndUtc <= nowUtc) is { } locked)
            return Fail($"\"{locked.Title}\" on {locked.Day:yyyy-MM-dd} has already ended and can't be removed any more.");

        return new Result(inserts, updates, deletes, null);

        static Result Fail(string error) =>
            new(Array.Empty<PlannedAppointment>(), Array.Empty<Update>(), Array.Empty<ScheduleAppointmentRow>(), error);
    }
}
