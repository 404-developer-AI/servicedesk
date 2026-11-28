import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { DateTimePicker } from "@/components/ui/datetime-picker";
import { useServerNowMs, useServerOffsetMinutes, useServerTimeZone } from "@/hooks/useServerTime";
import { parseDuration } from "@/lib/formDraft";
import { cn } from "@/lib/utils";

/// Date-and-time and duration inputs of the form fill dialog (shared by the
/// DateTime / Duration fields and the "Extra days" rows).

/// `futureOnly` (v0.1.58): the field has a trigger key, so a trigger may use
/// it as the pending till — past days are disabled; the server refuses a new
/// or changed moment that is not in the future.
export function DateTimeControl({ value, onChange, disabled, futureOnly }: {
  value: string | null; onChange: (v: string | null) => void; disabled?: boolean; futureOnly?: boolean;
}) {
  const offset = useServerOffsetMinutes();
  const zone = useServerTimeZone();
  const nowMs = useServerNowMs();
  const minUtc = futureOnly && nowMs !== null ? new Date(nowMs).toISOString() : null;
  return (
    <DateTimePicker value={value} offsetMinutes={offset ?? 0} timeZone={zone} onChange={onChange} minUtc={minUtc}
      disabled={disabled} placeholder="Pick date and time" className="w-64" />
  );
}


/// Duration as two pickers — hours and quarter hours — instead of free
/// "h:mm" typing. The draft keeps the "h:mm" text, so validation and the
/// stored minutes are unchanged. An existing answer off the 15-minute grid
/// (or above the hour list) is kept as an extra option.
const DURATION_HOURS = 24;
const DURATION_MINUTES = [0, 15, 30, 45];

export function DurationControl({ id, value, disabled, ring, onChange }: {
  id: string;
  value: string;
  disabled?: boolean;
  ring: string;
  onChange: (v: string) => void;
}) {
  const total = parseDuration(value);
  const hours = total === null ? null : Math.floor(total / 60);
  const minutes = total === null ? null : total % 60;
  const hourOptions = Array.from({ length: Math.max(DURATION_HOURS, hours ?? 0) + 1 }, (_, i) => i);
  const minuteOptions = minutes !== null && !DURATION_MINUTES.includes(minutes)
    ? [...DURATION_MINUTES, minutes].sort((a, b) => a - b)
    : DURATION_MINUTES;
  const emit = (h: number, m: number) => onChange(`${h}:${String(m).padStart(2, "0")}`);
  const trigger = cn("h-9 border-glass-strong bg-glass text-sm tabular-nums focus:ring-0", ring);

  return (
    <div className="flex items-center gap-2">
      <Select disabled={disabled} value={hours === null ? "__none" : String(hours)}
        onValueChange={(v) => (v === "__none" ? onChange("") : emit(Number(v), minutes ?? 0))}>
        <SelectTrigger id={id} aria-label="Hours" className={cn(trigger, "w-24")}>
          <SelectValue placeholder="Hours" />
        </SelectTrigger>
        <SelectContent className="max-h-72 border-glass bg-popover/90 backdrop-blur-xl">
          <SelectItem value="__none"><span className="text-muted-foreground">—</span></SelectItem>
          {hourOptions.map((h) => <SelectItem key={h} value={String(h)}>{h} h</SelectItem>)}
        </SelectContent>
      </Select>
      <Select disabled={disabled} value={minutes === null ? "__none" : String(minutes)}
        onValueChange={(v) => (v === "__none" ? onChange("") : emit(hours ?? 0, Number(v)))}>
        <SelectTrigger aria-label="Minutes" className={cn(trigger, "w-28")}>
          <SelectValue placeholder="Minutes" />
        </SelectTrigger>
        <SelectContent className="border-glass bg-popover/90 backdrop-blur-xl">
          <SelectItem value="__none"><span className="text-muted-foreground">—</span></SelectItem>
          {minuteOptions.map((m) => <SelectItem key={m} value={String(m)}>{String(m).padStart(2, "0")} min</SelectItem>)}
        </SelectContent>
      </Select>
    </div>
  );
}

