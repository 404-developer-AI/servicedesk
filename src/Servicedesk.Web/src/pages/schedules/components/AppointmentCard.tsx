import * as React from "react";
import { AlertTriangle, ChevronDown, ChevronRight, ExternalLink, Trash2 } from "lucide-react";
import { AgentPicker } from "@/components/AgentPicker";
import { RichTextEditor } from "@/components/RichTextEditor";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { formatTime } from "@/lib/dateFormat";
import type { CalendarBusyItem } from "@/lib/forms-api";
import type { ScheduleSync } from "@/lib/calendar-schedules-api";
import { minuteToTime } from "@/lib/timeOfDay";
import { cn } from "@/lib/utils";
import { TimeRange } from "./ScheduleSlotEditor";
import type { GridAppointment } from "./weekGrid";

const SYNC_LABEL: Record<ScheduleSync["status"], string> = {
  Pending: "Being written to Outlook…",
  Synced: "In Outlook",
  Failed: "Not synced",
  CancelPending: "Being cancelled…",
  Cancelled: "Cancelled",
};

/// The Outlook state of one saved appointment: one word, "Open in Outlook"
/// once it is there, the reason when it could not be written.
export function ScheduleSyncBadge({ sync, assigned }: { sync: ScheduleSync | null | undefined; assigned: boolean }) {
  if (!assigned) return <span className="sd-schedule-sync text-[11px] text-muted-foreground">No agent — not planned</span>;
  if (!sync) return null;
  return (
    <span className="sd-schedule-sync inline-flex flex-wrap items-center gap-1.5 text-[11px]">
      <span className={cn(
        "rounded-md border px-1.5 py-px font-medium",
        sync.status === "Failed" ? "border-destructive/40 bg-destructive/10 text-destructive" : "border-glass-strong text-muted-foreground",
      )} title={sync.status === "Failed" ? sync.lastError : undefined}>
        {SYNC_LABEL[sync.status]}
      </span>
      {sync.status === "Synced" && sync.webLink && (
        <a href={sync.webLink} target="_blank" rel="noreferrer noopener"
          className="inline-flex items-center gap-1 text-primary underline-offset-2 hover:underline">
          Open in Outlook <ExternalLink className="h-3 w-3" />
        </a>
      )}
    </span>
  );
}

/// One appointment in the week planner. Ended appointments are history and
/// read-only; the rest can change title, times, agent and description.
export function AppointmentCard({ value, onChange, onRemove, clashes, zone, dirty }: {
  value: GridAppointment;
  onChange: (next: GridAppointment) => void;
  onRemove: () => void;
  clashes: CalendarBusyItem[];
  zone: string | null;
  /** Changed since the last save: the sync state shown is the old one. */
  dirty: boolean;
}) {
  const [open, setOpen] = React.useState(false);
  const id = `sd-appt-${value.key}`;

  if (value.ended) {
    return (
      <div className="sd-schedule-appt sd-schedule-appt-ended rounded-lg border border-glass bg-glass/50 p-3 opacity-70">
        <p className="truncate text-sm font-medium text-foreground">{value.title}</p>
        <p className="mt-0.5 text-xs text-muted-foreground">
          {minuteToTime(value.startMinute)} – {minuteToTime(value.endMinute)} · {value.userName ?? "No agent"} · Ended
        </p>
      </div>
    );
  }

  return (
    <div className={cn("sd-schedule-appt rounded-lg border bg-glass p-3", clashes.length > 0 ? "border-amber-400/50" : "border-glass")}>
      <div className="flex items-start gap-2">
        <Input id={`${id}-title`} value={value.title} maxLength={250} aria-label="Title" placeholder="Title"
          className="h-8 flex-1 text-sm font-medium" onChange={(e) => onChange({ ...value, title: e.target.value })} />
        <Button type="button" variant="ghost" size="icon" className="h-8 w-8 shrink-0 text-muted-foreground hover:text-destructive"
          aria-label="Remove appointment" onClick={onRemove}>
          <Trash2 className="h-3.5 w-3.5" />
        </Button>
      </div>
      <div className="mt-2 flex flex-wrap items-center gap-2">
        <TimeRange idPrefix={id} start={value.startMinute} end={value.endMinute}
          onChange={(startMinute, endMinute) => onChange({ ...value, startMinute, endMinute })} />
        <div className="min-w-44 flex-1">
          <AgentPicker value={value.userId} placeholder="Pick an agent" className="h-8"
            onChange={(userId) => onChange({ ...value, userId, userName: null })} />
        </div>
      </div>

      {clashes.length > 0 && (
        <p className="sd-availability mt-2 flex items-start gap-1.5 text-[11px] text-amber-800 dark:text-amber-200">
          <AlertTriangle className="mt-px h-3.5 w-3.5 shrink-0" />
          <span>
            Already booked: {clashes.map((c) => `${formatTime(c.startUtc, zone)}–${formatTime(c.endUtc, zone)} ${c.isPrivate || !c.subject ? "Busy" : c.subject}`).join(", ")}
          </span>
        </p>
      )}

      <div className="mt-2 flex flex-wrap items-center justify-between gap-2">
        <button type="button" onClick={() => setOpen((o) => !o)}
          className="inline-flex items-center gap-1 text-xs text-muted-foreground hover:text-foreground">
          {open ? <ChevronDown className="h-3.5 w-3.5" /> : <ChevronRight className="h-3.5 w-3.5" />}
          Description{value.bodyHtml && !open ? " (filled in)" : ""}
        </button>
        {value.id && !dirty && <ScheduleSyncBadge sync={value.sync} assigned={!!value.userId} />}
        {(!value.id || dirty) && <span className="text-[11px] text-muted-foreground">Not saved yet</span>}
      </div>
      {open && (
        <div className="mt-2">
          <RichTextEditor content={value.bodyHtml} onChange={(html) => onChange({ ...value, bodyHtml: html })}
            minHeight="100px" maxHeight="240px" placeholder="What this appointment is about — shown in Outlook." />
        </div>
      )}
    </div>
  );
}
