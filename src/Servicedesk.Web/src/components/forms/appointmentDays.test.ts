import { describe, expect, it } from "vitest";
import type { FormField, FormOutlookMapping } from "@/lib/forms-api";
import { draftFromAnswers, draftToInput, emptyDraft, validateDraft, type DayDraftRow, type DraftValue, type FormDraft } from "@/lib/formDraft";
import { outlookProblems, usedFieldIds } from "@/pages/settings/templates/outlookMapping";
import { extraDayTimes, followAppointment } from "./appointmentDays";
import { displayValue } from "./formAnswerDisplay";

const field = (id: string, type: FormField["type"], extra: Partial<FormField> = {}) =>
  ({ id, type, label: id, help: "", required: false, width: "full", defaultValue: "", ...extra }) as FormField;

const fields = [
  field("start", "DateTime"), field("dur", "Duration", { durationFrom: "start" }), field("days", "AppointmentDays", { maxRows: 4 }),
];

const rows = (v: DraftValue | undefined): DayDraftRow[] => (v?.kind === "days" ? v.value : []);

const mapping: FormOutlookMapping = {
  enabled: true, titleFieldId: "t", startFieldId: "start", endFieldId: "dur", techniciansFieldId: "techs",
  extraDaysFieldId: "days",
};

describe("multi-day appointments (v0.1.69)", () => {
  it("starts with one day and sends nothing for the extra days", () => {
    const d = emptyDraft(fields);
    expect(d.days).toEqual({ kind: "days", value: [] });
    expect(draftToInput(fields, d).days).toBeUndefined();
  });

  it("pre-fills an added day one day after the day before, same time and duration", () => {
    const before: FormDraft = {
      ...emptyDraft(fields),
      start: { kind: "datetime", value: "2030-12-02T08:00:00.000Z" },
      dur: { kind: "text", value: "8:00" },
    };
    const next: FormDraft = { ...before, days: { kind: "days", value: [{ key: "a", start: null, duration: "" }] } };
    followAppointment(mapping, fields, "days", before, next);
    expect(next.days).toEqual({ kind: "days", value: [{ key: "a", start: "2030-12-03T08:00:00.000Z", duration: "8:00" }] });

    // A third day follows the second (which the agent shortened).
    const before2: FormDraft = { ...next, days: { kind: "days", value: [{ key: "a", start: "2030-12-03T08:00:00.000Z", duration: "4:00" }] } };
    const next2: FormDraft = { ...before2, days: { kind: "days", value: [...rows(before2.days), { key: "b", start: null, duration: "" }] } };
    followAppointment(mapping, fields, "days", before2, next2);
    expect(rows(next2.days)[1])
      .toMatchObject({ start: "2030-12-04T08:00:00.000Z", duration: "4:00" });
  });

  it("round-trips stored days, validates rows and shows them in the read view", () => {
    const stored = [{ start: "2030-12-03T08:00:00Z", minutes: 240 }];
    const d = draftFromAnswers(fields, { days: stored });
    expect(draftToInput(fields, d).days).toEqual(stored);
    expect(extraDayTimes(rows(d.days)[0])).toEqual({
      startUtc: "2030-12-03T08:00:00Z", endUtc: "2030-12-03T12:00:00.000Z",
    });
    expect(validateDraft(fields, { ...d, days: { kind: "days", value: [{ key: "x", start: null, duration: "1:00" }] } }).days)
      .toBe("Every day needs a start and a duration.");
    expect(displayValue(fields[2], stored, "UTC")).toMatch(/^Day 2: .* \(4:00\)$/);
  });

  it("maps the extra days field like any other property", () => {
    expect(usedFieldIds(mapping).has("days")).toBe(true);
    expect(outlookProblems(mapping, fields)).toEqual([]);
  });
});
