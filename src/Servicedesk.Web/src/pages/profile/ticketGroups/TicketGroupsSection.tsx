import * as React from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { useAuth } from "@/auth/authStore";
import { useTheme } from "@/app/ThemeProvider";
import { Switch } from "@/components/ui/switch";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { colorPillStyle } from "@/lib/colorPill";
import { preferencesApi } from "@/lib/preferences-api";
import { taxonomyApi } from "@/lib/taxonomy-api";
import { flagColors, useTicketFlagSettings } from "@/lib/ticketFlags";
import {
  DEFAULT_TICKET_GROUP_PREFERENCE,
  withGroupMode,
  type GroupCollapseMode,
  type TicketGroupPreference,
} from "@/lib/ticketGroupCollapse";
import { userApi } from "@/lib/users-api";
import { viewDisplayConfig } from "@/lib/viewFilters";
import { viewApi } from "@/lib/views-api";
import { groupRowsForView, LISTABLE_GROUP_BY, type GroupRow } from "./groupRows";
import { ModeToggle } from "./ModeToggle";

const PREF_KEY = ["preferences", "ticket-groups"] as const;

/// Profile → Ticket list groups: which group bars start collapsed (general
/// default + per view, per group) and the red dot on a collapsed group with
/// New/Open tickets. A click on a bar in the list stays a toggle for the
/// moment; only this section saves.
export function TicketGroupsSection() {
  const { user } = useAuth();
  const queryClient = useQueryClient();

  const { data: pref } = useQuery({ queryKey: PREF_KEY, queryFn: preferencesApi.getTicketGroups, staleTime: 5 * 60_000 });
  const { data: views } = useQuery({ queryKey: ["views"], queryFn: viewApi.list, staleTime: 60_000 });

  // Only views that show group bars: a grouping or at least one float.
  const groupedViews = React.useMemo(
    () =>
      (views ?? [])
        .map((v) => ({ view: v, config: viewDisplayConfig(v) }))
        .filter(({ config }) => !!config.groupBy || config.priorityFloat || config.callbackFloat || config.researchFloat),
    [views],
  );
  const [pickedViewId, setPickedViewId] = React.useState<string | null>(null);
  const selected = groupedViews.find((g) => g.view.id === pickedViewId) ?? groupedViews[0];

  const save = useMutation({
    mutationFn: preferencesApi.setTicketGroups,
    onMutate: async (next: TicketGroupPreference) => {
      await queryClient.cancelQueries({ queryKey: PREF_KEY });
      const previous = queryClient.getQueryData<TicketGroupPreference>(PREF_KEY);
      queryClient.setQueryData(PREF_KEY, next);
      return { previous };
    },
    onError: (_err, _next, ctx) => {
      queryClient.setQueryData(PREF_KEY, ctx?.previous);
      toast.error("Failed to save group preferences");
    },
    onSuccess: (res) => queryClient.setQueryData(PREF_KEY, res),
  });

  const current = pref ?? DEFAULT_TICKET_GROUP_PREFERENCE;
  const defaultLabel = current.collapsedByDefault ? "collapsed" : "expanded";

  return (
    <section className="glass-card space-y-4 p-6">
      <div className="flex items-baseline justify-between gap-3">
        <div className="text-sm font-medium">Ticket list groups</div>
        <div className="text-[11px] text-muted-foreground">Saved to your account — applies on every device.</div>
      </div>
      <p className="text-xs text-muted-foreground">
        Choose which group bars in your views start expanded or collapsed. Clicking a bar in the list still
        toggles it for the moment; this only sets how a view opens.
      </p>

      <div className="flex items-start justify-between gap-4">
        <span className="min-w-0 space-y-0.5">
          <span className="block text-sm">Groups start</span>
          <span className="block text-xs text-muted-foreground">
            Your default for every view and every group, including groups that appear later (a new agent or status).
          </span>
        </span>
        <ModeToggle
          label="Groups start"
          value={current.collapsedByDefault ? "collapsed" : "expanded"}
          options={[
            { value: "expanded", label: "Expanded" },
            { value: "collapsed", label: "Collapsed" },
          ]}
          onChange={(v) => save.mutate({ ...current, collapsedByDefault: v === "collapsed" })}
        />
      </div>

      <label className="flex items-start justify-between gap-4">
        <span className="min-w-0 space-y-0.5">
          <span className="block text-sm">Red dot on a collapsed group with New or Open tickets</span>
          <span className="block text-xs text-muted-foreground">
            Shows at a glance that a collapsed group holds tickets waiting to be picked up.
          </span>
        </span>
        <Switch
          checked={current.openDot}
          onCheckedChange={(on) => save.mutate({ ...current, openDot: on })}
          aria-label="Red dot on a collapsed group with New or Open tickets"
        />
      </label>

      <div className="space-y-3 border-t border-glass pt-4">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <div className="text-sm">Per view</div>
            <div className="text-xs text-muted-foreground">Override your default for single groups in one view.</div>
          </div>
          {groupedViews.length > 0 && selected && (
            <Select value={selected.view.id} onValueChange={setPickedViewId}>
              <SelectTrigger className="h-9 min-w-[240px]" aria-label="View">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {groupedViews.map(({ view }) => (
                  <SelectItem key={view.id} value={view.id}>
                    {view.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          )}
        </div>

        {selected ? (
          <ViewGroupList
            viewId={selected.view.id}
            config={selected.config}
            pref={current}
            defaultLabel={defaultLabel}
            currentUserId={user?.id}
            onChange={(next) => save.mutate(next)}
          />
        ) : (
          <p className="text-xs text-muted-foreground">None of your views shows group bars.</p>
        )}
      </div>
    </section>
  );
}

function ViewGroupList({
  viewId,
  config,
  pref,
  defaultLabel,
  currentUserId,
  onChange,
}: {
  viewId: string;
  config: ReturnType<typeof viewDisplayConfig>;
  pref: TicketGroupPreference;
  defaultLabel: string;
  currentUserId?: string;
  onChange: (next: TicketGroupPreference) => void;
}) {
  const theme = useTheme();
  const groupBy = config.groupBy ?? null;
  // Same query keys as the ticket list, so the cache is shared.
  const statuses = useQuery({ queryKey: ["taxonomy", "statuses"], queryFn: () => taxonomyApi.statuses.list(), enabled: groupBy === "statusId", staleTime: 60_000 });
  const priorities = useQuery({ queryKey: ["taxonomy", "priorities"], queryFn: () => taxonomyApi.priorities.list(), enabled: groupBy === "priorityId", staleTime: 60_000 });
  const queues = useQuery({ queryKey: ["taxonomy", "queues"], queryFn: () => taxonomyApi.queues.list(), enabled: groupBy === "queueId", staleTime: 60_000 });
  const categories = useQuery({ queryKey: ["taxonomy", "categories"], queryFn: () => taxonomyApi.categories.list(), enabled: groupBy === "categoryId", staleTime: 60_000 });
  const agents = useQuery({ queryKey: ["agents"], queryFn: userApi.listAgents, enabled: groupBy === "assigneeUserId", staleTime: 5 * 60_000 });
  const { data: flagSettings } = useTicketFlagSettings();

  const rows: GroupRow[] = groupRowsForView(config, {
    statuses: statuses.data,
    priorities: priorities.data,
    queues: queues.data,
    categories: categories.data,
    agents: agents.data,
    currentUserId,
    flagColors: flagColors(flagSettings),
  });
  const overrides = pref.views[viewId] ?? {};
  const hasOverrides = Object.keys(overrides).length > 0;
  const openEnded = !!groupBy && !LISTABLE_GROUP_BY.includes(groupBy);

  return (
    <div className="rounded-md border border-glass-strong">
      {rows.map((row, i) => (
        <div key={row.key} className={`flex flex-wrap items-center justify-between gap-3 px-4 py-2 ${i ? "border-t border-glass" : ""}`}>
          <div className="flex min-w-0 items-center gap-3">
            <span
              className="inline-flex max-w-[260px] items-center truncate rounded border px-2 py-0.5 text-xs font-medium"
              style={colorPillStyle(row.color ?? "#6b7280", theme)}
            >
              {row.label}
            </span>
            <span className="text-[11px] text-muted-foreground">
              {row.hint}
              {row.pickup && pref.openDot ? " · red dot" : ""}
            </span>
          </div>
          <ModeToggle<"default" | GroupCollapseMode>
            label={`Start state of ${row.label}`}
            value={overrides[row.key] ?? "default"}
            options={[
              { value: "default", label: `Default (${defaultLabel})` },
              { value: "expanded", label: "Expanded" },
              { value: "collapsed", label: "Collapsed" },
            ]}
            onChange={(v) => onChange(withGroupMode(pref, viewId, row.key, v === "default" ? null : v))}
          />
        </div>
      ))}
      <div className={`flex items-center justify-between gap-3 px-4 py-2 ${rows.length ? "border-t border-glass" : ""}`}>
        <span className="text-xs text-muted-foreground">
          {openEnded
            ? "This view groups by requester or company; those groups follow your default."
            : "Groups that appear later in this view follow your default."}
        </span>
        <button
          type="button"
          disabled={!hasOverrides}
          onClick={() => onChange({ ...pref, views: Object.fromEntries(Object.entries(pref.views).filter(([id]) => id !== viewId)) })}
          className="text-xs text-primary hover:underline disabled:cursor-not-allowed disabled:text-muted-foreground disabled:no-underline"
        >
          Reset this view
        </button>
      </div>
    </div>
  );
}
