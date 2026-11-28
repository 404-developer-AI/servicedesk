import type { FormField, FormOutlookMapping } from "@/lib/forms-api";
import { durationEndIso, parseDuration, type DayDraftRow, type FormDraft } from "@/lib/formDraft";

/// Fill-dialog helpers for a form that plans Outlook appointments. The server
/// re-checks everything (FormOutlookMapping.ReadDays / TicketFormService).

/// The first day of the appointment as field ids (the template's start + end).
export interface AppointmentDayFields {
  startFieldId: string;
  endFieldId: string;
}

export function firstDay(outlook: FormOutlookMapping | null | undefined): AppointmentDayFields | null {
  return outlook?.startFieldId && outlook.endFieldId
    ? { startFieldId: outlook.startFieldId, endFieldId: outlook.endFieldId }
    : null;
}

/// The first day's start and end from the draft. The end is a DateTime
/// field, or start + duration for a Duration end field.
export function dayTimes(day: AppointmentDayFields, fields: FormField[], draft: FormDraft): { startUtc: string | null; endUtc: string | null } {
  const startV = draft[day.startFieldId];
  const endV = draft[day.endFieldId];
  const endField = fields.find((x) => x.id === day.endFieldId);
  return {
    startUtc: startV?.kind === "datetime" ? startV.value : null,
    endUtc: endField?.type === "Duration"
      ? durationEndIso(endField, draft)
      : endV?.kind === "datetime" ? endV.value : null,
  };
}

/// v0.1.69 — an extra day's start and end (start + duration).
export function extraDayTimes(row: DayDraftRow): { startUtc: string | null; endUtc: string | null } {
  const minutes = parseDuration(row.duration);
  const ms = row.start ? Date.parse(row.start) : NaN;
  return {
    startUtc: row.start,
    endUtc: minutes && minutes > 0 && !Number.isNaN(ms) ? new Date(ms + minutes * 60_000).toISOString() : null,
  };
}

const DAY_MS = 24 * 60 * 60_000;
const hmm = (minutes: number) => `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, "0")}`;

/// Keeps the appointment helpers in step after a change to `fieldId`:
/// - a first-day start picked while its end is still empty: the end follows
///   (1 hour), so the agent only adjusts it when the work takes longer;
/// - a day added under "Extra days" starts one day after the day before it,
///   at the same time and for the same duration.
export function followAppointment(outlook: FormOutlookMapping | null | undefined, fields: FormField[], fieldId: string,
  before: FormDraft, next: FormDraft): void {
  const day1 = firstDay(outlook);
  const v = next[fieldId];
  if (day1 && fieldId === day1.startFieldId && v?.kind === "datetime" && v.value) {
    const end = before[day1.endFieldId];
    if (end?.kind === "datetime" && !end.value)
      next[day1.endFieldId] = { kind: "datetime", value: new Date(Date.parse(v.value) + 60 * 60_000).toISOString() };
  }
  if (day1 && fieldId === outlook?.extraDaysFieldId && v?.kind === "days") {
    const old = before[fieldId];
    const known = new Set(old?.kind === "days" ? old.value.map((r) => r.key) : []);
    const rows = v.value.map((r, i) => {
      if (known.has(r.key) || r.start) return r;
      const prev = i > 0 ? extraDayTimes(v.value[i - 1]) : dayTimes(day1, fields, next);
      if (!prev.startUtc) return r;
      const minutes = prev.endUtc ? (Date.parse(prev.endUtc) - Date.parse(prev.startUtc)) / 60_000 : 0;
      return {
        ...r,
        start: new Date(Date.parse(prev.startUtc) + DAY_MS).toISOString(),
        duration: minutes > 0 ? hmm(Math.round(minutes)) : r.duration,
      };
    });
    next[fieldId] = { kind: "days", value: rows };
  }
}

/// v0.1.61 — the technicians picked in the mapped field (one or several).
export function pickedTechnicians(draft: FormDraft, fieldId: string | null | undefined): { id: string; organizer?: boolean }[] {
  const v = fieldId ? draft[fieldId] : undefined;
  if (v?.kind === "agents") return v.value;
  if (v?.kind === "ref" && v.value) return [v.value];
  return [];
}
