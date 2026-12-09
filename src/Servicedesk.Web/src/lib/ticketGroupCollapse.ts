import type { TicketListItem } from "@/lib/ticket-api";

/// Profile → Ticket list groups: which group bars of the ticket list start
/// collapsed. Server-validated document under one user_preferences key
/// (`TicketGroupPreferences` on the API) — keep the key set in lockstep.
export type GroupCollapseMode = "expanded" | "collapsed";

export type TicketGroupPreference = {
  collapsedByDefault: boolean;
  /// Red dot on a collapsed group that holds New/Open tickets.
  openDot: boolean;
  /// viewId → group key → mode. A missing key follows `collapsedByDefault`.
  views: Record<string, Record<string, GroupCollapseMode>>;
};

/// Factory state until the agent saves anything: all expanded, dot on.
export const DEFAULT_TICKET_GROUP_PREFERENCE: TicketGroupPreference = {
  collapsedByDefault: false,
  openDot: true,
  views: {},
};

// Group keys of the ticket list. The float buckets and the empty group are
// produced by GroupedTicketList; "__me__" stands for the signed-in agent's
// own assignee group, so one choice works for every agent.
export const FLOAT_GROUP_KEYS = {
  priority: "__float__",
  callback: "__float_callback__",
  research: "__float_research__",
} as const;
export const NULL_GROUP_KEY = "__null__";
export const ME_GROUP_KEY = "__me__";

/// The preference key a list group is stored under.
export function preferenceGroupKey(
  groupKey: string,
  groupBy: string | null | undefined,
  currentUserId: string | undefined,
): string {
  return groupBy === "assigneeUserId" && currentUserId && groupKey === currentUserId
    ? ME_GROUP_KEY
    : groupKey;
}

/// Whether a group starts collapsed in a view: the view's own choice for
/// that group, else the agent's general default.
export function startsCollapsed(
  pref: TicketGroupPreference | undefined,
  viewId: string | null | undefined,
  preferenceKey: string,
): boolean {
  const p = pref ?? DEFAULT_TICKET_GROUP_PREFERENCE;
  const mode = viewId ? p.views[viewId]?.[preferenceKey] : undefined;
  return mode ? mode === "collapsed" : p.collapsedByDefault;
}

/// Tickets that still need picking up: status category New or Open.
export function hasPickupWork(items: readonly TicketListItem[]): boolean {
  return items.some((t) => t.statusStateCategory === "New" || t.statusStateCategory === "Open");
}

/// The document with one group of one view set to `mode`, or back to the
/// default when `mode` is null. Empty views are dropped (the server does too).
export function withGroupMode(
  pref: TicketGroupPreference,
  viewId: string,
  preferenceKey: string,
  mode: GroupCollapseMode | null,
): TicketGroupPreference {
  const groups = { ...(pref.views[viewId] ?? {}) };
  if (mode) groups[preferenceKey] = mode;
  else delete groups[preferenceKey];
  const views = { ...pref.views };
  if (Object.keys(groups).length > 0) views[viewId] = groups;
  else delete views[viewId];
  return { ...pref, views };
}
