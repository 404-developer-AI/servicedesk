import { Plus, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { APPOINTMENT_DAYS_MAX, type FormField } from "@/lib/forms-api";
import { newRowKey, type DayDraftRow } from "@/lib/formDraft";
import { cn } from "@/lib/utils";
import { DateTimeControl, DurationControl } from "./FormTimeControls";

/// v0.1.69 — "Extra days" of a multi-day Outlook appointment. The form starts
/// with one day (the template's start + end fields); "Add a day" adds a row
/// with its own start and duration, up to the field's maximum. A new row is
/// pre-filled from the day before it by the fill dialog (appointmentDays.ts).
export function AppointmentDaysControl({ field: f, value, onChange, disabled, invalid }: {
  field: FormField;
  value: DayDraftRow[];
  onChange: (v: DayDraftRow[]) => void;
  disabled?: boolean;
  invalid?: boolean;
}) {
  const max = Math.min(Math.max(f.maxRows ?? APPOINTMENT_DAYS_MAX, 1), APPOINTMENT_DAYS_MAX);
  const set = (key: string, patch: Partial<DayDraftRow>) =>
    onChange(value.map((r) => (r.key === key ? { ...r, ...patch } : r)));

  return (
    <div className="sd-appointment-days space-y-2">
      {value.map((r, i) => (
        <div key={r.key}
          className={cn("flex flex-wrap items-center gap-2 rounded-md border border-glass-strong bg-glass px-2.5 py-2",
            invalid && (!r.start || !r.duration) && "border-rose-500/60")}>
          <span className="w-12 text-xs font-medium text-muted-foreground">Day {i + 2}</span>
          <DateTimeControl value={r.start} disabled={disabled} onChange={(v) => set(r.key, { start: v })} />
          <DurationControl id={`${f.id}-${r.key}`} value={r.duration} disabled={disabled} ring=""
            onChange={(v) => set(r.key, { duration: v })} />
          <Button type="button" variant="ghost" size="icon" className="ml-auto h-8 w-8" disabled={disabled}
            aria-label={`Remove day ${i + 2}`} onClick={() => onChange(value.filter((x) => x.key !== r.key))}>
            <X className="h-4 w-4" />
          </Button>
        </div>
      ))}
      {value.length < max ? (
        <Button type="button" variant="outline" size="sm" className="h-8 text-xs" disabled={disabled}
          onClick={() => onChange([...value, { key: newRowKey(), start: null, duration: "" }])}>
          <Plus className="mr-1 h-3.5 w-3.5" /> Add a day
        </Button>
      ) : (
        <p className="text-[11px] text-muted-foreground">At most {max + 1} days.</p>
      )}
    </div>
  );
}
