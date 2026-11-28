import { formInputCn } from "@/components/forms/FormFieldInput";
import { APPOINTMENT_DAYS_MAX, type FormField } from "@/lib/forms-api";
import { cn } from "@/lib/utils";

/// v0.1.69 — designer setting of an "Extra days" field: how many days an
/// appointment may span in total (the first day + extra days, max 5).
export function AppointmentDaysProps({ field: f, onChange }: {
  field: FormField;
  onChange: (patch: Partial<FormField>) => void;
}) {
  const extra = Math.min(Math.max(f.maxRows ?? APPOINTMENT_DAYS_MAX, 1), APPOINTMENT_DAYS_MAX);
  return (
    <label className="block space-y-1">
      <span className="text-[11px] font-medium text-muted-foreground">Days per appointment</span>
      <select value={extra} onChange={(e) => onChange({ maxRows: Number(e.target.value) })} className={cn(formInputCn, "h-9")}>
        {Array.from({ length: APPOINTMENT_DAYS_MAX }, (_, i) => i + 1).map((n) => (
          <option key={n} value={n}>Up to {n + 1} days</option>
        ))}
      </select>
      <span className="block text-[11px] text-muted-foreground/70">
        The form starts with one day; the agent adds days as needed. Map this field under Outlook appointment → Extra days.
      </span>
    </label>
  );
}
