import * as React from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Plus } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { weekdayShortName } from "@/lib/dateFormat";
import { ApiError, errorMessage } from "@/lib/http";
import { cn } from "@/lib/utils";
import {
  SCHEDULES_KEY, WORK_WEEK, hasWeekday, scheduleKeys, schedulesApi, toggleWeekday, type ScheduleTemplateInput,
} from "@/lib/calendar-schedules-api";
import { ScheduleSlotEditor, type SlotFields } from "./ScheduleSlotEditor";

const LABEL = "text-xs font-medium text-muted-foreground";

type KeyedSlot = SlotFields & { key: number };
let slotSeq = 0;

const emptySlot = (prev?: SlotFields): KeyedSlot => {
  const start = prev ? Math.min(prev.endMinute, 23 * 60) : 9 * 60;
  return { key: ++slotSeq, title: "", startMinute: start, endMinute: Math.min(start + 60, 1440), bodyHtml: "", userId: null };
};

/// Create or edit a schedule template: a name, the days it repeats on and
/// its appointments per day (title, from–to, default agent, description).
/// Templates are shared by everyone with Calendar schedules; editing one
/// never changes weeks that are already planned.
export function ScheduleTemplateDialog({ templateId, open, onOpenChange, maxSlots }: {
  templateId: string | null; open: boolean; onOpenChange: (open: boolean) => void; maxSlots: number;
}) {
  const qc = useQueryClient();
  const existing = useQuery({
    queryKey: scheduleKeys.template(templateId ?? "new"),
    queryFn: () => schedulesApi.template(templateId!),
    enabled: open && !!templateId,
  });
  const [name, setName] = React.useState("");
  const [description, setDescription] = React.useState("");
  const [weekdays, setWeekdays] = React.useState(WORK_WEEK);
  const [slots, setSlots] = React.useState<KeyedSlot[]>(() => [emptySlot()]);
  const [version, setVersion] = React.useState<number | undefined>(undefined);

  React.useEffect(() => {
    if (!open) return;
    if (!templateId) {
      setName(""); setDescription(""); setWeekdays(WORK_WEEK); setSlots([emptySlot()]); setVersion(undefined);
    } else if (existing.data) {
      const t = existing.data.template;
      setName(t.name); setDescription(t.description); setWeekdays(t.weekdays); setVersion(t.version);
      setSlots(existing.data.slots.map((s) => ({
        key: ++slotSeq, title: s.title, startMinute: s.startMinute, endMinute: s.endMinute, bodyHtml: s.bodyHtml, userId: s.defaultUserId,
      })));
    }
  }, [open, templateId, existing.data]);

  const save = useMutation({
    mutationFn: () => {
      const input: ScheduleTemplateInput = {
        name: name.trim(), description: description.trim(), weekdays, version,
        slots: slots.map((s) => ({ title: s.title.trim(), startMinute: s.startMinute, endMinute: s.endMinute, bodyHtml: s.bodyHtml, defaultUserId: s.userId })),
      };
      return templateId ? schedulesApi.updateTemplate(templateId, input) : schedulesApi.createTemplate(input);
    },
    onSuccess: () => {
      toast.success(templateId ? "Template saved" : "Template created");
      void qc.invalidateQueries({ queryKey: SCHEDULES_KEY });
      onOpenChange(false);
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) void existing.refetch();
      toast.error(errorMessage(err, "Could not save the template."));
    },
  });

  const update = (i: number, next: SlotFields) => setSlots((s) => s.map((x, n) => (n === i ? { ...next, key: x.key } : x)));
  const move = (i: number, d: -1 | 1) => setSlots((s) => {
    const copy = [...s];
    [copy[i], copy[i + d]] = [copy[i + d], copy[i]];
    return copy;
  });
  const valid = !!name.trim() && weekdays > 0 && slots.length > 0
    && slots.every((s) => s.title.trim() && s.endMinute > s.startMinute);

  return (
    <Dialog open={open} onOpenChange={(o) => { if (!save.isPending) onOpenChange(o); }}>
      <DialogContent className="sd-schedule-template-dialog flex max-h-[90vh] w-[calc(100vw-2rem)] max-w-4xl flex-col">
        <DialogHeader>
          <DialogTitle>{templateId ? "Edit template" : "New template"}</DialogTitle>
          <DialogDescription>
            The appointments that come back every day. When you plan a week you can still change the agent and the
            times per day; weeks that are already planned keep their own copy.
          </DialogDescription>
        </DialogHeader>

        {templateId && existing.isLoading ? (
          <div className="space-y-2"><Skeleton className="h-9 w-full" /><Skeleton className="h-24 w-full" /></div>
        ) : (
          <div className="-mx-1 min-h-0 flex-1 space-y-4 overflow-y-auto px-1">
            <div className="grid gap-3 sm:grid-cols-2">
              <div className="space-y-1.5">
                <label htmlFor="sd-st-name" className={LABEL}>Name</label>
                <Input id="sd-st-name" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} placeholder="e.g. Monitoring rota" />
              </div>
              <div className="space-y-1.5">
                <span className={LABEL}>Repeats on</span>
                <div className="flex flex-wrap gap-1" role="group" aria-label="Repeats on">
                  {Array.from({ length: 7 }, (_, i) => (
                    <button key={i} type="button" aria-pressed={hasWeekday(weekdays, i)} onClick={() => setWeekdays((w) => toggleWeekday(w, i))}
                      className={cn(
                        "sd-weekday-toggle h-8 min-w-11 rounded-md border px-2 text-xs font-medium transition-colors",
                        hasWeekday(weekdays, i) ? "border-primary/50 bg-primary/10 text-foreground" : "border-glass text-muted-foreground hover:text-foreground",
                      )}>
                      {weekdayShortName(i)}
                    </button>
                  ))}
                </div>
              </div>
            </div>
            <div className="space-y-1.5">
              <label htmlFor="sd-st-desc" className={LABEL}>Notes (optional, only shown here)</label>
              <Input id="sd-st-desc" value={description} maxLength={2000} onChange={(e) => setDescription(e.target.value)}
                placeholder="e.g. Who is on monitoring duty, three blocks a day" />
            </div>

            <div className="space-y-2">
              <span className={LABEL}>Appointments per day</span>
              {slots.map((s, i) => (
                <ScheduleSlotEditor key={s.key} index={i} count={slots.length} value={s} agentLabel="No default agent"
                  onChange={(next) => update(i, next)} onMove={(d) => move(i, d)}
                  onRemove={() => setSlots((all) => all.filter((_, n) => n !== i))} />
              ))}
              <Button type="button" variant="outline" size="sm" disabled={slots.length >= maxSlots}
                onClick={() => setSlots((all) => [...all, emptySlot(all[all.length - 1])])}>
                <Plus className="mr-1.5 h-3.5 w-3.5" /> Add appointment
              </Button>
              {slots.length >= maxSlots && (
                <p className="text-xs text-muted-foreground">A template holds at most {maxSlots} appointments per day (Settings → Microsoft 365).</p>
              )}
            </div>
          </div>
        )}

        <DialogFooter>
          <Button variant="ghost" onClick={() => onOpenChange(false)} disabled={save.isPending}>Cancel</Button>
          <Button onClick={() => save.mutate()} disabled={!valid || save.isPending}>
            {save.isPending ? "Saving…" : "Save template"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
