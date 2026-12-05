import * as React from "react";
import { ArrowDown, ArrowUp, ChevronDown, ChevronRight, Trash2 } from "lucide-react";
import { AgentPicker } from "@/components/AgentPicker";
import { RichTextEditor } from "@/components/RichTextEditor";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { minuteToTime, timeToMinute } from "@/lib/timeOfDay";
import { cn } from "@/lib/utils";

/// The fields one appointment shares in a template and in a planned week:
/// title, from–to (server-local time), agent and an optional description
/// (rich text, goes into the Outlook appointment). The description folds
/// away so a day with several appointments stays scannable.
export interface SlotFields {
  title: string;
  startMinute: number;
  endMinute: number;
  bodyHtml: string;
  userId: string | null;
}

export function TimeRange({ start, end, onChange, disabled, idPrefix }: {
  start: number; end: number; onChange: (start: number, end: number) => void; disabled?: boolean; idPrefix: string;
}) {
  // Local text so a half-typed time does not snap back while typing.
  const [from, setFrom] = React.useState(minuteToTime(start));
  const [to, setTo] = React.useState(end >= 1440 ? "23:59" : minuteToTime(end));
  React.useEffect(() => setFrom(minuteToTime(start)), [start]);
  React.useEffect(() => setTo(end >= 1440 ? "23:59" : minuteToTime(end)), [end]);
  const invalid = !(end > start);
  return (
    <div className="flex items-center gap-1.5">
      <Input id={`${idPrefix}-from`} type="time" value={from} disabled={disabled} aria-label="From" className="h-8 w-[6.5rem] px-2 text-xs"
        onChange={(e) => { setFrom(e.target.value); const m = timeToMinute(e.target.value); if (m !== null) onChange(m, end); }} />
      <span className="text-xs text-muted-foreground">–</span>
      <Input id={`${idPrefix}-to`} type="time" value={to} disabled={disabled} aria-label="To" aria-invalid={invalid}
        className={cn("h-8 w-[6.5rem] px-2 text-xs", invalid && !disabled && "border-destructive/60")}
        onChange={(e) => { setTo(e.target.value); const m = timeToMinute(e.target.value); if (m !== null) onChange(start, m); }} />
    </div>
  );
}

export function ScheduleSlotEditor({ value, onChange, onRemove, onMove, index, count, agentLabel }: {
  value: SlotFields;
  onChange: (next: SlotFields) => void;
  onRemove: () => void;
  onMove: (delta: -1 | 1) => void;
  index: number;
  count: number;
  agentLabel: string;
}) {
  const [open, setOpen] = React.useState(false);
  const id = `sd-slot-${index}`;
  return (
    <div className="sd-schedule-slot rounded-lg border border-glass bg-glass p-3">
      <div className="flex flex-wrap items-center gap-2">
        <Input id={`${id}-title`} value={value.title} maxLength={250} placeholder="e.g. Monitoring check" aria-label="Title"
          className="h-8 min-w-48 flex-1 text-sm" onChange={(e) => onChange({ ...value, title: e.target.value })} />
        <TimeRange idPrefix={id} start={value.startMinute} end={value.endMinute}
          onChange={(startMinute, endMinute) => onChange({ ...value, startMinute, endMinute })} />
        <div className="w-52">
          <AgentPicker value={value.userId} placeholder={agentLabel} className="h-8"
            onChange={(userId) => onChange({ ...value, userId })} />
        </div>
        <div className="ml-auto flex items-center">
          <Button type="button" variant="ghost" size="icon" className="h-8 w-8" aria-label="Move up" disabled={index === 0} onClick={() => onMove(-1)}>
            <ArrowUp className="h-3.5 w-3.5" />
          </Button>
          <Button type="button" variant="ghost" size="icon" className="h-8 w-8" aria-label="Move down" disabled={index === count - 1} onClick={() => onMove(1)}>
            <ArrowDown className="h-3.5 w-3.5" />
          </Button>
          <Button type="button" variant="ghost" size="icon" className="h-8 w-8 text-muted-foreground hover:text-destructive" aria-label="Remove appointment" onClick={onRemove}>
            <Trash2 className="h-3.5 w-3.5" />
          </Button>
        </div>
      </div>
      <button type="button" onClick={() => setOpen((o) => !o)}
        className="mt-2 inline-flex items-center gap-1 text-xs text-muted-foreground hover:text-foreground">
        {open ? <ChevronDown className="h-3.5 w-3.5" /> : <ChevronRight className="h-3.5 w-3.5" />}
        Description{value.bodyHtml && !open ? " (filled in)" : ""}
      </button>
      {open && (
        <div className="mt-2">
          <RichTextEditor content={value.bodyHtml} onChange={(html) => onChange({ ...value, bodyHtml: html })}
            minHeight="110px" maxHeight="280px" placeholder="What this appointment is about — shown in Outlook." />
        </div>
      )}
    </div>
  );
}
