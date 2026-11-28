import { describe, expect, it } from "vitest";
import type { FormField, FormOutlookMapping } from "@/lib/forms-api";
import type { FormDraft } from "@/lib/formDraft";
import { outlookProblems, pruneOutlook, usedFieldIds } from "@/pages/settings/templates/outlookMapping";
import { appointmentDays, dayTimes, followStart } from "./appointmentDays";

const field = (id: string, type: FormField["type"], extra: Partial<FormField> = {}) =>
  ({ id, type, label: id, help: "", required: false, width: "full", defaultValue: "", ...extra }) as FormField;

const fields = [
  field("start", "DateTime"), field("end", "DateTime"),
  field("start2", "DateTime"), field("dur2", "Duration", { durationFrom: "start2" }),
];

const mapping: FormOutlookMapping = {
  enabled: true, titleFieldId: "t", startFieldId: "start", endFieldId: "end", techniciansFieldId: "techs",
  extraDays: [{ startFieldId: "start2", endFieldId: "dur2" }],
};

describe("multi-day appointments (v0.1.68)", () => {
  it("lists the first day and every complete extra day", () => {
    expect(appointmentDays(mapping)).toEqual([
      { startFieldId: "start", endFieldId: "end" },
      { startFieldId: "start2", endFieldId: "dur2" },
    ]);
    expect(appointmentDays({ ...mapping, extraDays: [{ startFieldId: "start2", endFieldId: null }] })).toHaveLength(1);
  });

  it("reads an extra day's end from its duration", () => {
    const draft: FormDraft = {
      start2: { kind: "datetime", value: "2030-12-03T08:00:00.000Z" },
      dur2: { kind: "text", value: "4:00" },
    };
    expect(dayTimes({ startFieldId: "start2", endFieldId: "dur2" }, fields, draft))
      .toEqual({ startUtc: "2030-12-03T08:00:00.000Z", endUtc: "2030-12-03T12:00:00.000Z" });
  });

  it("lets an empty end follow its own day's start", () => {
    const before: FormDraft = { end: { kind: "datetime", value: "" } };
    const next: FormDraft = { ...before, start: { kind: "datetime", value: "2030-12-02T08:00:00.000Z" } };
    followStart(appointmentDays(mapping), "start", before, next);
    expect(next.end).toEqual({ kind: "datetime", value: "2030-12-02T09:00:00.000Z" });
  });

  it("counts extra-day fields as used and flags half or removed days", () => {
    expect(usedFieldIds(mapping).has("dur2")).toBe(true);
    expect(outlookProblems(mapping, fields).some((p) => p.includes("day 2"))).toBe(false);
    const pruned = pruneOutlook(mapping, fields.filter((f) => f.id !== "dur2"));
    expect(pruned.extraDays).toEqual([{ startFieldId: "start2", endFieldId: null }]);
    expect(outlookProblems(pruned, fields)).toContain("Choose the start and end fields of day 2.");
  });
});
