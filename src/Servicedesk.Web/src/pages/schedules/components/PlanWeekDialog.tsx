import * as React from "react";
import { Button } from "@/components/ui/button";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from "@/components/ui/dialog";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { formatDateMedium, isoWeekNumber, isoWeekStart, shiftIsoDate } from "@/lib/dateFormat";
import type { ScheduleTemplate, ScheduleWeek } from "@/lib/calendar-schedules-api";
import { nextMonday } from "./weekGrid";

const WEEKS_AHEAD = 12;
const LABEL = "text-xs font-medium text-muted-foreground";

/// Step one of planning: which template, which week (this week or one of
/// the coming ones; next week by default). A week that is already planned
/// with that template opens instead of starting a second copy.
export function PlanWeekDialog({ open, onOpenChange, templates, weeks, today, initialTemplateId, onPlan, onOpenWeek }: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  templates: ScheduleTemplate[];
  weeks: ScheduleWeek[];
  today: string | null;
  initialTemplateId: string | null;
  onPlan: (templateId: string, weekStart: string) => void;
  onOpenWeek: (id: string) => void;
}) {
  const active = templates.filter((t) => !t.isArchived);
  const [templateId, setTemplateId] = React.useState<string>("");
  const [weekStart, setWeekStart] = React.useState<string>("");

  React.useEffect(() => {
    if (!open) return;
    setTemplateId(initialTemplateId ?? active[0]?.id ?? "");
    setWeekStart(today ? nextMonday(today) : "");
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps

  const mondays = today
    ? Array.from({ length: WEEKS_AHEAD }, (_, i) => shiftIsoDate(isoWeekStart(today), 7 * i))
    : [];
  const existing = weeks.find((w) => w.templateId === templateId && w.weekStart === weekStart);

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sd-schedule-plan-dialog max-w-md">
        <DialogHeader>
          <DialogTitle>Plan a week</DialogTitle>
          <DialogDescription>Start from a template; you assign the agents and adjust times on the next screen.</DialogDescription>
        </DialogHeader>
        {active.length === 0 ? (
          <p className="text-sm text-muted-foreground">Create a template first.</p>
        ) : (
          <div className="space-y-3">
            <div className="space-y-1.5">
              <span className={LABEL}>Template</span>
              <Select value={templateId} onValueChange={setTemplateId}>
                <SelectTrigger aria-label="Template"><SelectValue placeholder="Pick a template" /></SelectTrigger>
                <SelectContent>
                  {active.map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
            <div className="space-y-1.5">
              <span className={LABEL}>Week</span>
              <Select value={weekStart} onValueChange={setWeekStart}>
                <SelectTrigger aria-label="Week"><SelectValue placeholder="Pick a week" /></SelectTrigger>
                <SelectContent>
                  {mondays.map((m) => (
                    <SelectItem key={m} value={m}>
                      Week {isoWeekNumber(m)} · {formatDateMedium(m)} – {formatDateMedium(shiftIsoDate(m, 6))}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            {existing && (
              <p className="text-xs text-muted-foreground">This week is already planned with this template — open it to make changes.</p>
            )}
          </div>
        )}
        <DialogFooter>
          <Button variant="ghost" onClick={() => onOpenChange(false)}>Cancel</Button>
          {existing ? (
            <Button onClick={() => onOpenWeek(existing.id)}>Open planned week</Button>
          ) : (
            <Button disabled={!templateId || !weekStart} onClick={() => onPlan(templateId, weekStart)}>Continue</Button>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
