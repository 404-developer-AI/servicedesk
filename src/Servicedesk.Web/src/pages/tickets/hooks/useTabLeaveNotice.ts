import * as React from "react";
import { toast } from "sonner";
import { filterByTab, ticketsLeftTab, type TabSnapshot } from "@/lib/viewTabs";
import type { TicketListItem } from "@/lib/ticket-api";

// More tickets than this leaving at once gets one summary notice instead of
// one toast each: a burst of toasts blocks the page.
const MAX_SEPARATE_NOTICES = 3;

type Category = { id: string; name: string };

/**
 * A ticket that leaves the open tab (planned, moved) disappears live with a
 * short notice, so the agent knows where it went. Only two loaded results of
 * the same list query are compared: while the list loads (`items` undefined)
 * nothing happens, and a different `listKey` (view switch, column change,
 * re-applied view) starts over silently. Comparing against a list that is
 * still loading once reported every ticket of the tab as "left" and froze the
 * page for seconds.
 */
export function useTabLeaveNotice(opts: {
  enabled: boolean;
  listKey: string;
  items: readonly TicketListItem[] | undefined;
  tab: string;
  tabCategoryIds: readonly string[];
  categories: readonly Category[] | undefined;
}) {
  const { enabled, listKey, items, tab, tabCategoryIds, categories } = opts;
  const snapshotRef = React.useRef<TabSnapshot | null>(null);

  React.useEffect(() => {
    if (!enabled) { snapshotRef.current = null; return; }
    if (!items) return;
    const inTab = filterByTab(items, tab, tabCategoryIds);
    const next: TabSnapshot = { listKey, tab, ids: new Map(inTab.map((t) => [t.id, t.number])) };
    const prev = snapshotRef.current;
    snapshotRef.current = next;

    const left = ticketsLeftTab(prev, next);
    if (left.length === 0 || !prev) return;
    if (left.length > MAX_SEPARATE_NOTICES) {
      toast(`${left.length} tickets left this tab`);
      return;
    }
    for (const id of left) {
      const moved = items.find((t) => t.id === id);
      const where = moved?.categoryId ? categories?.find((c) => c.id === moved.categoryId)?.name : null;
      toast(`#${prev.ids.get(id)} left this tab${where ? ` — now in ${where}` : ""}`);
    }
  }, [enabled, listKey, items, tab, tabCategoryIds, categories]);
}
