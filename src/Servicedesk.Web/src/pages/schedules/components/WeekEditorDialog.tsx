import * as React from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertTriangle, RefreshCw, Trash2 } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateMedium, isoWeekNumber, serverTodayIso, shiftIsoDate } from "@/lib/dateFormat";
import { ApiError, errorMessage } from "@/lib/http";
import {
  SCHEDULES_KEY, WORK_WEEK, scheduleKeys, schedulesApi, type ScheduleAppointment, type ScheduleConfig,
} from "@/lib/calendar-schedules-api";
import { WeekDayRow } from "./WeekDayRow";
import {
  assignDay, availabilityWindow, byDay, clashesFor, newAppointment, toInput, validationError, visibleDays, withKeys,
  type GridAppointment,
} from "./weekGrid";

export type WeekTarget = { kind: "week"; id: string } | { kind: "draft"; templateId: string; weekStart: string };

const fields = (a: ScheduleAppointment) => JSON.stringify([a.title, a.startMinute, a.endMinute, a.bodyHtml, a.userId, a.day]);

/// The week planner: every day of the week with its appointments. Pick one
/// agent per appointment or one for the whole day, change a time where that
/// day differs, save — the whole week goes to the agents' Outlook calendars.
/// A new week starts from its template; a saved week opens as it was saved.
export function WeekEditorDialog({ target, onClose, onOpenWeek, config }: {
  target: WeekTarget | null;
  onClose: () => void;
  onOpenWeek: (id: string) => void;
  config: ScheduleConfig | undefined;
}) {
  const qc = useQueryClient();
  const zone = useServerTimeZone();
  const today = serverTodayIso(zone);
  const weekId = target?.kind === "week" ? target.id : null;

  const week = useQuery({
    queryKey: scheduleKeys.week(weekId ?? "none"),
    queryFn: () => schedulesApi.week(weekId!),
    enabled: !!weekId,
    // While something is on its way to Outlook, look again shortly (only
    // when calendar planning is on — otherwise the rows just wait).
    refetchInterval: (q) => (config?.calendarEnabled
      && (q.state.data?.appointments ?? []).some((a) => a.sync?.status === "Pending" || a.sync?.status === "CancelPending") ? 5_000 : false),
  });
  const draft = useQuery({
    queryKey: target?.kind === "draft" ? scheduleKeys.draft(target.templateId, target.weekStart) : ["none"],
    queryFn: () => schedulesApi.draft((target as { templateId: string }).templateId, (target as { weekStart: string }).weekStart),
    enabled: target?.kind === "draft",
    staleTime: Infinity,
  });
  const templates = useQuery({ queryKey: scheduleKeys.templates(), queryFn: schedulesApi.templates, enabled: !!target });

  const [list, setList] = React.useState<GridAppointment[]>([]);
  const [name, setName] = React.useState("");
  const [baseline, setBaseline] = React.useState<Map<string, string>>(new Map());
  const [edited, setEdited] = React.useState(false);
  const [showAll, setShowAll] = React.useState(false);
  const [confirmDelete, setConfirmDelete] = React.useState(false);

  React.useEffect(() => { setEdited(false); setShowAll(false); setConfirmDelete(false); }, [weekId, target?.kind]);

  // Load the week (or the template draft). A refetch while the user is
  // editing only refreshes the Outlook status, never their changes.
  React.useEffect(() => {
    const data = week.data;
    if (!data) return;
    if (!edited) {
      setList(withKeys(data.appointments));
      setName(data.week.name);
      setBaseline(new Map(data.appointments.map((a) => [a.id!, fields(a)])));
    } else {
      const sync = new Map(data.appointments.map((a) => [a.id, a.sync]));
      setList((l) => l.map((a) => (a.id ? { ...a, sync: sync.get(a.id) ?? null } : a)));
    }
  }, [week.data]); // eslint-disable-line react-hooks/exhaustive-deps
  React.useEffect(() => {
    if (!draft.data || target?.kind !== "draft") return;
    // Slots that are already over are not planned any more.
    setList(withKeys(draft.data.appointments.filter((a) => !a.ended)));
    setName(draft.data.name);
    setBaseline(new Map());
  }, [draft.data]); // eslint-disable-line react-hooks/exhaustive-deps

  const monday = week.data?.week.weekStart ?? (target?.kind === "draft" ? target.weekStart : null);
  const templateId = week.data?.week.templateId ?? (target?.kind === "draft" ? target.templateId : null);
  const weekdays = templates.data?.find((t) => t.id === templateId)?.weekdays ?? WORK_WEEK;
  const maxPerDay = config?.maxAppointmentsPerDay ?? 15;
  const needsSignIn = !!config?.calendarEnabled && !config.microsoftSignIn;

  const change = (fn: (l: GridAppointment[]) => GridAppointment[]) => { setEdited(true); setList(fn); };
  const isDirty = (a: GridAppointment) => !a.id || baseline.get(a.id) !== fields(a);

  // One free/busy call for the whole week; clashes are advice only.
  const win = availabilityWindow(list, zone);
  const busy = useQuery({
    queryKey: [...SCHEDULES_KEY, "availability", weekId, win?.userIds.join(","), win?.startUtc, win?.endUtc],
    queryFn: () => schedulesApi.availability(win!.userIds, win!.startUtc, win!.endUtc, weekId),
    enabled: !!win && !!config?.calendarEnabled,
    staleTime: 60_000,
    retry: false,
  });
  const busyMap = React.useMemo(() => new Map((busy.data?.users ?? []).map((u) => [u.userId, u.items])), [busy.data]);

  const save = useMutation({
    mutationFn: () => {
      const input = toInput(list, name.trim());
      return weekId
        ? schedulesApi.updateWeek(weekId, { ...input, version: week.data!.week.version })
        : schedulesApi.createWeek({ ...input, templateId: templateId!, weekStart: monday! });
    },
    onSuccess: (r) => {
      toast.success(config?.calendarEnabled
        ? "Week saved — the appointments are on their way to Outlook"
        : "Week saved — it goes to Outlook once calendar planning is switched on");
      setEdited(false);
      void qc.invalidateQueries({ queryKey: SCHEDULES_KEY });
      if (!weekId) onOpenWeek(r.id);
    },
    onError: (err) => {
      const existing = err instanceof ApiError ? (err.body as { existingId?: string } | null)?.existingId : undefined;
      toast.error(errorMessage(err, "Could not save the week."));
      if (existing) onOpenWeek(existing);
    },
  });
  const remove = useMutation({
    mutationFn: () => schedulesApi.deleteWeek(weekId!),
    onSuccess: () => {
      toast.success("Week deleted — its upcoming appointments are removed from Outlook");
      void qc.invalidateQueries({ queryKey: SCHEDULES_KEY });
      onClose();
    },
    onError: (err) => toast.error(errorMessage(err, "Could not delete the week.")),
  });
  const retry = useMutation({
    mutationFn: () => schedulesApi.retryWeek(weekId!),
    onSuccess: () => { toast.success("Trying again"); void week.refetch(); },
    onError: (err) => toast.error(errorMessage(err, "Could not retry.")),
  });

  const loading = (weekId && week.isLoading) || (target?.kind === "draft" && draft.isLoading);
  const failed = list.filter((a) => a.sync?.status === "Failed" && !isDirty(a)).length;
  const error = validationError(list, maxPerDay);
  const busyAny = save.isPending || remove.isPending;
  const weekLabel = monday ? `Week ${isoWeekNumber(monday)} · ${formatDateMedium(monday)} – ${formatDateMedium(shiftIsoDate(monday, 6))}` : "";

  return (
    <Dialog open={!!target} onOpenChange={(o) => { if (!o && !busyAny) onClose(); }}>
      <DialogContent className="sd-schedule-week-dialog flex h-[90vh] w-[calc(100vw-2rem)] max-w-6xl flex-col">
        <DialogHeader>
          <DialogTitle>{weekId ? "Planned week" : "Plan a week"}</DialogTitle>
          <DialogDescription>
            {weekLabel}{templateId && templates.data ? ` · template ${templates.data.find((t) => t.id === templateId)?.name ?? "removed"}` : ""}
          </DialogDescription>
        </DialogHeader>

        {needsSignIn && (
          <p className="flex items-center gap-2 rounded-md border border-amber-400/45 bg-amber-100/60 px-3 py-2 text-xs text-amber-900 dark:bg-amber-400/10 dark:text-amber-100">
            <AlertTriangle className="h-3.5 w-3.5 shrink-0" />
            Planning in Outlook needs a Microsoft 365 sign-in. Sign out and sign in with Microsoft to save this week.
          </p>
        )}

        {loading || !monday ? (
          <div className="space-y-3"><Skeleton className="h-9 w-72" /><Skeleton className="h-32 w-full" /><Skeleton className="h-32 w-full" /></div>
        ) : (
          <div className="-mx-1 min-h-0 flex-1 space-y-3 overflow-y-auto px-1">
            <div className="flex flex-wrap items-center gap-3">
              <Input value={name} maxLength={200} aria-label="Week name" className="h-9 w-72"
                onChange={(e) => { setEdited(true); setName(e.target.value); }} />
              <label className="inline-flex items-center gap-2 text-xs text-muted-foreground">
                <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
                Show every day of the week
              </label>
              {failed > 0 && (
                <Button variant="outline" size="sm" className="ml-auto" disabled={retry.isPending || needsSignIn} onClick={() => retry.mutate()}>
                  <RefreshCw className="mr-1.5 h-3.5 w-3.5" /> Retry {failed} not synced
                </Button>
              )}
            </div>
            {!config?.calendarEnabled && (
              <p className="text-xs text-muted-foreground">
                Calendar planning is switched off (Settings → Microsoft 365): the week is saved and written to Outlook once it is switched on.
              </p>
            )}
            {visibleDays(monday, weekdays, list, showAll).map((day) => {
              const items = byDay(list, day);
              return (
                <WeekDayRow key={day} day={day} items={items} all={list} zone={zone} today={today} isDirty={isDirty}
                  canAdd={items.length < maxPerDay}
                  clashes={(a) => clashesFor(a, busyMap, zone)}
                  onAssignDay={(userId) => change((l) => assignDay(l, day, userId, null))}
                  onChange={(next) => change((l) => l.map((a) => (a.key === next.key ? next : a)))}
                  onRemove={(key) => change((l) => l.filter((a) => a.key !== key))}
                  onAdd={() => change((l) => [...l, newAppointment(day, items[items.length - 1])])} />
              );
            })}
          </div>
        )}

        <DialogFooter className="items-center gap-2 sm:justify-between">
          <div className="flex items-center gap-2">
            {weekId && (
              confirmDelete ? (
                <>
                  <span className="text-xs text-muted-foreground">Delete this week? Upcoming appointments are removed from Outlook.</span>
                  <Button variant="destructive" size="sm" disabled={busyAny || needsSignIn} onClick={() => remove.mutate()}>Delete</Button>
                  <Button variant="ghost" size="sm" onClick={() => setConfirmDelete(false)}>Keep</Button>
                </>
              ) : (
                <Button variant="ghost" size="sm" className="text-muted-foreground hover:text-destructive" disabled={busyAny} onClick={() => setConfirmDelete(true)}>
                  <Trash2 className="mr-1.5 h-3.5 w-3.5" /> Delete week
                </Button>
              )
            )}
          </div>
          <div className="flex items-center gap-2">
            {error && <span className="text-xs text-destructive">{error}</span>}
            <Button variant="ghost" onClick={onClose} disabled={busyAny}>Close</Button>
            <Button onClick={() => save.mutate()} disabled={busyAny || !!error || needsSignIn || !name.trim() || (!!weekId && !edited)}>
              {save.isPending ? "Saving…" : weekId ? "Save changes" : "Plan week"}
            </Button>
          </div>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
