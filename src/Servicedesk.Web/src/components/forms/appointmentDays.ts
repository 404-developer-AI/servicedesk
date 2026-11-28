import type { FormField, FormOutlookMapping } from "@/lib/forms-api";
import { durationEndIso, type FormDraft } from "@/lib/formDraft";

/// Fill-dialog helpers for a form that plans Outlook appointments. The server
/// re-checks everything (FormOutlookMapping.ReadDays / TicketFormService).

/// One day of the appointment as field ids: the first day, then the
/// template's extra days (v0.1.68).
export interface AppointmentDayFields {
  startFieldId: string;
  endFieldId: string;
}

export function appointmentDays(outlook: FormOutlookMapping | null | undefined): AppointmentDayFields[] {
  if (!outlook) return [];
  const days = [{ startFieldId: outlook.startFieldId, endFieldId: outlook.endFieldId }, ...(outlook.extraDays ?? [])];
  return days.filter((d): d is AppointmentDayFields => !!d.startFieldId && !!d.endFieldId);
}

/// A day's start and end from the draft. The end is a DateTime field, or
/// start + duration for a Duration end field.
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

/// A start picked while its day's end is still empty: the end follows
/// (1 hour), so the agent only adjusts it when the work takes longer.
export function followStart(days: AppointmentDayFields[], fieldId: string, before: FormDraft, next: FormDraft): void {
  const v = next[fieldId];
  if (v?.kind !== "datetime" || !v.value) return;
  for (const day of days) {
    if (day.startFieldId !== fieldId) continue;
    const end = before[day.endFieldId];
    if (end?.kind === "datetime" && !end.value)
      next[day.endFieldId] = { kind: "datetime", value: new Date(Date.parse(v.value) + 60 * 60_000).toISOString() };
  }
}

/// v0.1.61 — the technicians picked in the mapped field (one or several).
export function pickedTechnicians(draft: FormDraft, fieldId: string | null | undefined): { id: string; organizer?: boolean }[] {
  const v = fieldId ? draft[fieldId] : undefined;
  if (v?.kind === "agents") return v.value;
  if (v?.kind === "ref" && v.value) return [v.value];
  return [];
}
