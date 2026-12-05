import { Plus } from "lucide-react";
import { AgentPicker } from "@/components/AgentPicker";
import { Button } from "@/components/ui/button";
import { formatWeekdayDay } from "@/lib/dateFormat";
import type { CalendarBusyItem } from "@/lib/forms-api";
import { cn } from "@/lib/utils";
import { AppointmentCard } from "./AppointmentCard";
import { dayAgent, type GridAppointment } from "./weekGrid";

/// One day of the week planner: the day, one agent for the whole day (fills
/// every upcoming appointment of that day) and the day's appointments.
export function WeekDayRow({ day, items, all, onAssignDay, onChange, onRemove, onAdd, clashes, zone, isDirty, today, canAdd }: {
  day: string;
  items: GridAppointment[];
  all: GridAppointment[];
  onAssignDay: (userId: string | null) => void;
  onChange: (next: GridAppointment) => void;
  onRemove: (key: string) => void;
  onAdd: () => void;
  clashes: (a: GridAppointment) => CalendarBusyItem[];
  zone: string | null;
  isDirty: (a: GridAppointment) => boolean;
  today: string | null;
  canAdd: boolean;
}) {
  const past = !!today && day < today;
  const editable = items.some((a) => !a.ended);
  return (
    <section className={cn("sd-schedule-day rounded-xl border border-glass p-3", day === today && "border-primary/40")}>
      <div className="mb-2.5 flex flex-wrap items-center gap-3">
        <h3 className="w-28 text-sm font-semibold text-foreground">
          {formatWeekdayDay(day)}
          {day === today && <span className="ml-1.5 text-[11px] font-medium text-primary">Today</span>}
        </h3>
        {editable && (
          <div className="flex items-center gap-2">
            <span className="text-xs text-muted-foreground">Agent for the whole day</span>
            <div className="w-56">
              <AgentPicker value={dayAgent(all, day)} placeholder={items.length ? "Mixed or none" : "—"} className="h-8"
                onChange={onAssignDay} />
            </div>
          </div>
        )}
        {!past && (
          <Button type="button" variant="ghost" size="sm" className="ml-auto h-8" disabled={!canAdd} onClick={onAdd}>
            <Plus className="mr-1 h-3.5 w-3.5" /> Add appointment
          </Button>
        )}
      </div>
      {items.length === 0 ? (
        <p className="px-1 py-2 text-xs text-muted-foreground">No appointments on this day.</p>
      ) : (
        <div className="grid gap-2 md:grid-cols-2 xl:grid-cols-3">
          {items.map((a) => (
            <AppointmentCard key={a.key} value={a} zone={zone} clashes={clashes(a)} dirty={isDirty(a)}
              onChange={onChange} onRemove={() => onRemove(a.key)} />
          ))}
        </div>
      )}
    </section>
  );
}
