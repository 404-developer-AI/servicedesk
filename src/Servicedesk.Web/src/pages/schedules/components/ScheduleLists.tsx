import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Archive, ArchiveRestore, CalendarRange, CalendarSync, Pencil } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { formatDateMedium, isoWeekNumber, shiftIsoDate, weekdayShortName } from "@/lib/dateFormat";
import { errorMessage } from "@/lib/http";
import { SCHEDULES_KEY, hasWeekday, schedulesApi, type ScheduleTemplate, type ScheduleWeek } from "@/lib/calendar-schedules-api";
import { cn } from "@/lib/utils";

const TH = "px-3 py-2.5 font-medium";

function Empty({ icon: Icon, text }: { icon: typeof CalendarSync; text: string }) {
  return (
    <div className="flex flex-col items-center gap-2 p-12 text-center">
      <Icon className="h-6 w-6 text-muted-foreground" />
      <p className="max-w-md text-sm text-muted-foreground">{text}</p>
    </div>
  );
}

function weekdaysLabel(mask: number): string {
  if (mask === 0b0011111) return "Mon – Fri";
  if (mask === 0b1111111) return "Every day";
  return Array.from({ length: 7 }, (_, i) => i).filter((i) => hasWeekday(mask, i)).map(weekdayShortName).join(", ");
}

/// Planned weeks, newest first, with how far each is in Outlook.
export function ScheduleWeekList({ weeks, today, onOpen }: { weeks: ScheduleWeek[]; today: string | null; onOpen: (id: string) => void }) {
  if (weeks.length === 0) return <Empty icon={CalendarRange} text="No weeks planned yet. Plan a week from a template to put its appointments in the agents' Outlook calendars." />;
  return (
    <table className="w-full text-sm">
      <thead className="sticky top-0 z-10 bg-popover">
        <tr className="border-b border-glass text-left text-[11px] uppercase tracking-wider text-muted-foreground/70">
          <th className={cn(TH, "pl-4")}>Week</th>
          <th className={TH}>Name</th>
          <th className={TH}>Appointments</th>
          <th className={TH}>Outlook</th>
          <th className={TH}>Last change</th>
        </tr>
      </thead>
      <tbody className="divide-y divide-glass">
        {weeks.map((w) => {
          const current = !!today && w.weekStart <= today && today <= shiftIsoDate(w.weekStart, 6);
          return (
            <tr key={w.id} className="sd-schedule-week-row cursor-pointer hover:bg-glass-hover" onClick={() => onOpen(w.id)}>
              <td className="px-4 py-2.5">
                <div className="font-medium text-foreground">Week {isoWeekNumber(w.weekStart)}{current && <span className="ml-1.5 text-[11px] text-primary">This week</span>}</div>
                <div className="text-xs text-muted-foreground">{formatDateMedium(w.weekStart)} – {formatDateMedium(shiftIsoDate(w.weekStart, 6))}</div>
              </td>
              <td className="px-3 py-2.5 text-foreground">{w.name}</td>
              <td className="px-3 py-2.5 text-muted-foreground">
                {w.appointmentCount}
                {w.unassignedCount > 0 && <span className="ml-1 text-amber-700 dark:text-amber-300">· {w.unassignedCount} without agent</span>}
              </td>
              <td className="px-3 py-2.5 text-xs">
                {w.failedCount > 0 ? <span className="text-destructive">{w.failedCount} not synced</span>
                  : w.pendingCount > 0 ? <span className="text-muted-foreground">Writing…</span>
                  : <span className="text-muted-foreground">Up to date</span>}
              </td>
              <td className="px-3 py-2.5 text-xs text-muted-foreground">{formatDateMedium(w.updatedUtc)}{w.updatedByName ? ` · ${w.updatedByName}` : ""}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

/// The shared templates; archived ones stay listed (greyed) so they can be restored.
export function ScheduleTemplateList({ templates, onEdit, onPlan }: {
  templates: ScheduleTemplate[]; onEdit: (id: string) => void; onPlan: (id: string) => void;
}) {
  const qc = useQueryClient();
  const archive = useMutation({
    mutationFn: ({ id, archived }: { id: string; archived: boolean }) => schedulesApi.archiveTemplate(id, archived),
    onSuccess: (_, v) => { toast.success(v.archived ? "Template archived" : "Template restored"); void qc.invalidateQueries({ queryKey: SCHEDULES_KEY }); },
    onError: (err) => toast.error(errorMessage(err, "Could not change the template.")),
  });
  if (templates.length === 0) return <Empty icon={CalendarSync} text="No templates yet. A template holds the appointments that come back every day, like a monitoring duty in three blocks." />;
  return (
    <table className="w-full text-sm">
      <thead className="sticky top-0 z-10 bg-popover">
        <tr className="border-b border-glass text-left text-[11px] uppercase tracking-wider text-muted-foreground/70">
          <th className={cn(TH, "pl-4")}>Template</th>
          <th className={TH}>Repeats on</th>
          <th className={TH}>Per day</th>
          <th className={TH}>Last change</th>
          <th className="px-4 py-2.5" />
        </tr>
      </thead>
      <tbody className="divide-y divide-glass">
        {templates.map((t) => (
          <tr key={t.id} className={cn("sd-schedule-template-row", t.isArchived && "opacity-60")}>
            <td className="px-4 py-2.5">
              <div className="font-medium text-foreground">{t.name}{t.isArchived && <span className="ml-1.5 text-[11px] text-muted-foreground">Archived</span>}</div>
              {t.description && <div className="line-clamp-1 text-xs text-muted-foreground">{t.description}</div>}
            </td>
            <td className="px-3 py-2.5 text-muted-foreground">{weekdaysLabel(t.weekdays)}</td>
            <td className="px-3 py-2.5 text-muted-foreground">{t.slotCount} appointment{t.slotCount === 1 ? "" : "s"}</td>
            <td className="px-3 py-2.5 text-xs text-muted-foreground">{formatDateMedium(t.updatedUtc)}{t.updatedByName ? ` · ${t.updatedByName}` : ""}</td>
            <td className="px-4 py-2.5">
              <div className="flex justify-end gap-1">
                {!t.isArchived && <Button variant="outline" size="sm" onClick={() => onPlan(t.id)}>Plan week</Button>}
                <Button variant="ghost" size="icon" className="h-8 w-8" aria-label="Edit template" onClick={() => onEdit(t.id)}>
                  <Pencil className="h-3.5 w-3.5" />
                </Button>
                <Button variant="ghost" size="icon" className="h-8 w-8" aria-label={t.isArchived ? "Restore template" : "Archive template"}
                  disabled={archive.isPending} onClick={() => archive.mutate({ id: t.id, archived: !t.isArchived })}>
                  {t.isArchived ? <ArchiveRestore className="h-3.5 w-3.5" /> : <Archive className="h-3.5 w-3.5" />}
                </Button>
              </div>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
