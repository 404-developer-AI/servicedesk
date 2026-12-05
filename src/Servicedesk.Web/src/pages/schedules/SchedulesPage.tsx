import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { useRouterState } from "@tanstack/react-router";
import { CalendarPlus, CalendarRange, LayoutTemplate, Plus } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { scheduleKeys, schedulesApi } from "@/lib/calendar-schedules-api";
import { cn } from "@/lib/utils";
import { PlanWeekDialog } from "./components/PlanWeekDialog";
import { ScheduleTemplateDialog } from "./components/ScheduleTemplateDialog";
import { ScheduleTemplateList, ScheduleWeekList } from "./components/ScheduleLists";
import { WeekEditorDialog, type WeekTarget } from "./components/WeekEditorDialog";

type Tab = "weeks" | "templates";

/// Calendar schedules — recurring weekly appointments (e.g. the monitoring
/// duty) planned into the agents' Outlook calendars. Templates hold the
/// appointments of a day; planning a week copies them onto every day, where
/// the agent and the times can still differ per day. `?week=<id>` /
/// `?template=<id>` open one (global search). Per-user flag, server-enforced.
export function SchedulesPage() {
  const [tab, setTab] = React.useState<Tab>("weeks");
  const [editingTemplate, setEditingTemplate] = React.useState<string | null | undefined>(undefined);
  const [planFor, setPlanFor] = React.useState<string | null | undefined>(undefined);
  const [target, setTarget] = React.useState<WeekTarget | null>(null);

  const config = useQuery({ queryKey: scheduleKeys.config(), queryFn: schedulesApi.config, staleTime: 60_000 });
  const templates = useQuery({ queryKey: scheduleKeys.templates(), queryFn: schedulesApi.templates });
  const weeks = useQuery({ queryKey: scheduleKeys.weeks(), queryFn: schedulesApi.weeks, refetchInterval: 60_000 });

  const searchStr = useRouterState({ select: (s) => s.location.searchStr });
  React.useEffect(() => {
    const p = new URLSearchParams(searchStr);
    const week = p.get("week");
    const template = p.get("template");
    if (week) setTarget({ kind: "week", id: week });
    else if (template) { setTab("templates"); setEditingTemplate(template); }
  }, [searchStr]);

  const tabs: { key: Tab; label: string; icon: typeof CalendarRange }[] = [
    { key: "weeks", label: "Planned weeks", icon: CalendarRange },
    { key: "templates", label: "Templates", icon: LayoutTemplate },
  ];
  const list = tab === "weeks" ? weeks : templates;

  return (
    <div className="sd-schedules flex min-h-0 w-full flex-1 flex-col gap-5">
      <header className="flex flex-wrap items-end justify-between gap-3">
        <div className="space-y-1">
          <h1 className="text-display-md font-semibold text-foreground">Schedules</h1>
          <p className="max-w-2xl text-sm text-muted-foreground">
            Appointments that come back every day, like a monitoring duty. Pick a template, choose the agent per
            appointment or per day and save — the whole week goes to the agents' Outlook calendars.
          </p>
        </div>
        <div className="flex gap-2">
          <Button variant="outline" onClick={() => setEditingTemplate(null)}><Plus className="mr-1.5 h-4 w-4" /> New template</Button>
          <Button onClick={() => setPlanFor(null)}><CalendarPlus className="mr-1.5 h-4 w-4" /> Plan week</Button>
        </div>
      </header>

      <div role="tablist" aria-label="Schedules" className="sd-schedules-tabs flex gap-1 border-b border-glass">
        {tabs.map(({ key, label, icon: Icon }) => (
          <button key={key} type="button" role="tab" aria-selected={tab === key} onClick={() => setTab(key)}
            className={cn(
              "-mb-px inline-flex items-center gap-2 border-b-2 px-3 pb-2.5 pt-1 text-sm font-medium transition-colors",
              tab === key ? "border-primary text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
            )}>
            <Icon className="h-4 w-4" /> {label}
          </button>
        ))}
      </div>

      <div className="glass-panel min-h-64 overflow-auto">
        {list.isLoading ? (
          <div className="space-y-2 p-4"><Skeleton className="h-10 w-full" /><Skeleton className="h-10 w-full" /></div>
        ) : list.isError ? (
          <p className="p-6 text-sm text-destructive">Could not load the schedules. Refresh to try again.</p>
        ) : tab === "weeks" ? (
          <ScheduleWeekList weeks={weeks.data?.items ?? []} today={weeks.data?.today ?? null} onOpen={(id) => setTarget({ kind: "week", id })} />
        ) : (
          <ScheduleTemplateList templates={templates.data ?? []} onEdit={setEditingTemplate} onPlan={(id) => setPlanFor(id)} />
        )}
      </div>

      <ScheduleTemplateDialog templateId={editingTemplate ?? null} open={editingTemplate !== undefined}
        onOpenChange={(o) => { if (!o) setEditingTemplate(undefined); }} maxSlots={config.data?.maxSlotsPerTemplate ?? 10} />
      <PlanWeekDialog open={planFor !== undefined} onOpenChange={(o) => { if (!o) setPlanFor(undefined); }}
        templates={templates.data ?? []} weeks={weeks.data?.items ?? []} today={weeks.data?.today ?? null}
        initialTemplateId={planFor ?? null}
        onPlan={(templateId, weekStart) => { setPlanFor(undefined); setTarget({ kind: "draft", templateId, weekStart }); }}
        onOpenWeek={(id) => { setPlanFor(undefined); setTarget({ kind: "week", id }); }} />
      <WeekEditorDialog target={target} config={config.data} onClose={() => setTarget(null)}
        onOpenWeek={(id) => setTarget({ kind: "week", id })} />
    </div>
  );
}
