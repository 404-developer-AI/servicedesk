import type { DisplayConfig } from "@/lib/ticket-api";
import type { Category, Priority, Queue, Status } from "@/lib/taxonomy-api";
import type { AgentUser } from "@/lib/users-api";
import { PRIORITY_FLOAT_COLOR } from "@/lib/ticketFlags";
import { FLOAT_GROUP_KEYS, ME_GROUP_KEY, NULL_GROUP_KEY } from "@/lib/ticketGroupCollapse";

/// One group a view can show, as offered on Profile → Ticket list groups.
export type GroupRow = {
  /// Preference key — the list's group key, or "__me__" for the agent's own.
  key: string;
  label: string;
  color?: string;
  hint: string;
  /// The group can hold New/Open tickets, so it can get the red dot.
  pickup?: boolean;
};

export type GroupSources = {
  statuses?: Status[];
  priorities?: Priority[];
  queues?: Queue[];
  categories?: Category[];
  agents?: AgentUser[];
  currentUserId?: string;
  flagColors: { callback: string; research: string };
};

/// Group-by fields whose groups can be listed up front. Requester and
/// company groups are open-ended, so they only follow the default.
export const LISTABLE_GROUP_BY = ["statusId", "priorityId", "queueId", "categoryId", "assigneeUserId"];

const byOrder = <T extends { sortOrder: number; name: string }>(a: T, b: T) =>
  a.sortOrder - b.sortOrder || a.name.localeCompare(b.name);

function taxonomyRows<T extends { id: string; name: string; sortOrder: number; isActive: boolean; color?: string }>(
  items: T[] | undefined,
  hint: string,
): GroupRow[] {
  return (items ?? [])
    .filter((x) => x.isActive)
    .sort(byOrder)
    .map((x) => ({ key: x.id, label: x.name, color: x.color, hint }));
}

/// The groups of one view in the list's order: the enabled float buckets
/// first, then the groups of the view's group-by field.
export function groupRowsForView(config: DisplayConfig, src: GroupSources): GroupRow[] {
  const rows: GroupRow[] = [];
  if (config.priorityFloat)
    rows.push({ key: FLOAT_GROUP_KEYS.priority, label: "Priority", color: PRIORITY_FLOAT_COLOR, hint: "Float", pickup: true });
  if (config.callbackFloat)
    rows.push({ key: FLOAT_GROUP_KEYS.callback, label: "Call-back", color: src.flagColors.callback, hint: "Float", pickup: true });
  if (config.researchFloat)
    rows.push({ key: FLOAT_GROUP_KEYS.research, label: "Research", color: src.flagColors.research, hint: "Float", pickup: true });

  switch (config.groupBy) {
    case "statusId":
      rows.push(
        ...(src.statuses ?? [])
          .filter((s) => s.isActive)
          .sort(byOrder)
          .map((s) => ({
            key: s.id,
            label: s.name,
            color: s.color,
            hint: `Status · ${s.stateCategory}`,
            pickup: s.stateCategory === "New" || s.stateCategory === "Open",
          })),
      );
      break;
    case "priorityId":
      rows.push(...taxonomyRows(src.priorities, "Priority"));
      break;
    case "queueId":
      rows.push(...taxonomyRows(src.queues, "Queue"));
      break;
    case "categoryId":
      rows.push({ key: NULL_GROUP_KEY, label: "Unassigned", hint: "No category" });
      rows.push(...taxonomyRows(src.categories, "Category"));
      break;
    case "assigneeUserId":
      rows.push({ key: NULL_GROUP_KEY, label: "Unassigned", hint: "Assignee" });
      rows.push({ key: ME_GROUP_KEY, label: "You", hint: "Your own tickets" });
      rows.push(
        ...(src.agents ?? [])
          .filter((a) => a.id !== src.currentUserId)
          .sort((a, b) => a.email.localeCompare(b.email))
          .map((a) => ({ key: a.id, label: a.email, hint: "Assignee" })),
      );
      break;
  }
  return rows;
}
