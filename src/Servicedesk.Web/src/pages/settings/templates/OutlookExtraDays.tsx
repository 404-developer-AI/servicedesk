import { Plus, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { formInputCn } from "@/components/forms/FormFieldInput";
import { MAX_EXTRA_DAYS, type FormField, type FormOutlookDay, type FormOutlookMapping } from "@/lib/forms-api";
import { dayEndCandidates, usedFieldIds } from "./outlookMapping";
import { cn } from "@/lib/utils";

/// v0.1.68 — the extra days of a multi-day Outlook appointment: each day maps
/// its own start (date and time) and end (date and time, or a duration from
/// that start). Every filled-in day becomes its own appointment; an empty or
/// hidden day is not planned. The server re-validates (FormOutlookMapping).
export function OutlookExtraDays({
  value,
  fields,
  onChange,
}: {
  value: FormOutlookMapping;
  fields: FormField[];
  onChange: (next: FormOutlookMapping) => void;
}) {
  const days = value.extraDays ?? [];
  const used = usedFieldIds(value);
  const setDays = (next: FormOutlookDay[]) => onChange({ ...value, extraDays: next.length > 0 ? next : null });
  const setDay = (i: number, patch: Partial<FormOutlookDay>) =>
    setDays(days.map((d, j) => (j === i ? { ...d, ...patch } : d)));

  const select = (label: string, current: string | null, candidates: FormField[], onPick: (id: string | null) => void) => (
    <label className="block min-w-0 flex-1 space-y-1">
      <span className="text-[11px] font-medium text-muted-foreground">{label}</span>
      <select value={current ?? ""} onChange={(e) => onPick(e.target.value || null)} className={cn(formInputCn, "h-9")}>
        <option value="">Choose a field</option>
        {candidates.map((f) => (
          <option key={f.id} value={f.id} disabled={used.has(f.id) && current !== f.id}>
            {f.label || "Untitled"}{f.type === "Duration" ? " (start + duration)" : ""}
          </option>
        ))}
      </select>
    </label>
  );

  const starts = fields.filter((f) => f.type === "DateTime");

  return (
    <div className="sd-outlook-extra-days space-y-2">
      <div className="space-y-0.5">
        <span className="text-[11px] font-medium text-muted-foreground">Extra days</span>
        <p className="text-[11px] text-muted-foreground/70">
          For work that spans several days. Each filled-in day becomes its own appointment for every technician
          (or its own Teams meeting). Put a day's fields behind a checkbox with “Show when” so they only appear when
          needed — an empty day is not planned.
        </p>
      </div>
      {days.map((d, i) => (
        <div key={i} className="flex items-end gap-2">
          {select(`Day ${i + 2} start`, d.startFieldId, starts, (id) =>
            // A duration end that counted from the old start no longer fits.
            setDay(i, { startFieldId: id, endFieldId: keepsEnd(fields, d.endFieldId, id) ? d.endFieldId : null }))}
          {select(`Day ${i + 2} end`, d.endFieldId, dayEndCandidates(fields, d), (id) => setDay(i, { endFieldId: id }))}
          <Button type="button" variant="ghost" size="icon" className="h-9 w-9 shrink-0" aria-label={`Remove day ${i + 2}`}
            onClick={() => setDays(days.filter((_, j) => j !== i))}>
            <X className="h-4 w-4" />
          </Button>
        </div>
      ))}
      {days.length < MAX_EXTRA_DAYS && (
        <Button type="button" variant="outline" size="sm" className="h-8 text-xs"
          onClick={() => setDays([...days, { startFieldId: null, endFieldId: null }])}>
          <Plus className="mr-1 h-3.5 w-3.5" /> Add a day
        </Button>
      )}
    </div>
  );
}

function keepsEnd(fields: FormField[], endId: string | null, startId: string | null): boolean {
  const end = fields.find((f) => f.id === endId);
  return !!end && (end.type !== "Duration" || end.durationFrom === startId);
}
