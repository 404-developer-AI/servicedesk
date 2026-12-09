import { describe, expect, it } from "vitest";
import type { TicketListItem } from "@/lib/ticket-api";
import {
  DEFAULT_TICKET_GROUP_PREFERENCE,
  ME_GROUP_KEY,
  hasPickupWork,
  preferenceGroupKey,
  startsCollapsed,
  withGroupMode,
  type TicketGroupPreference,
} from "./ticketGroupCollapse";

const VIEW = "11111111-1111-1111-1111-111111111111";
const ME = "22222222-2222-2222-2222-222222222222";

describe("ticket group start state", () => {
  it("starts every group expanded until the agent saves anything", () => {
    expect(startsCollapsed(undefined, VIEW, "__float__")).toBe(false);
    expect(DEFAULT_TICKET_GROUP_PREFERENCE.openDot).toBe(true);
  });

  it("uses the view's own choice before the general default", () => {
    const pref: TicketGroupPreference = { collapsedByDefault: true, openDot: true, views: { [VIEW]: { __float__: "expanded" } } };
    expect(startsCollapsed(pref, VIEW, "__float__")).toBe(false);
    expect(startsCollapsed(pref, VIEW, "__float_callback__")).toBe(true);
    expect(startsCollapsed(pref, null, "__float__")).toBe(true);
  });

  it("maps the agent's own assignee group to the shared 'You' key", () => {
    expect(preferenceGroupKey(ME, "assigneeUserId", ME)).toBe(ME_GROUP_KEY);
    expect(preferenceGroupKey(ME, "statusId", ME)).toBe(ME);
    expect(preferenceGroupKey("__null__", "assigneeUserId", ME)).toBe("__null__");
  });

  it("drops a view once its last override goes back to default", () => {
    const set = withGroupMode(DEFAULT_TICKET_GROUP_PREFERENCE, VIEW, "__float__", "collapsed");
    expect(set.views[VIEW]).toEqual({ __float__: "collapsed" });
    expect(withGroupMode(set, VIEW, "__float__", null).views).toEqual({});
  });

  it("counts only New and Open tickets for the red dot", () => {
    const t = (statusStateCategory: string) => ({ statusStateCategory }) as TicketListItem;
    expect(hasPickupWork([t("Pending"), t("Resolved")])).toBe(false);
    expect(hasPickupWork([t("Pending"), t("New")])).toBe(true);
    expect(hasPickupWork([t("Open")])).toBe(true);
  });
});
