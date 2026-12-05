import { describe, expect, it } from "vitest";
import {
  assignDay, availabilityWindow, clashesFor, dayAgent, nextMonday, toInput, validationError, visibleDays, withKeys,
} from "./weekGrid";
import type { ScheduleAppointment } from "@/lib/calendar-schedules-api";

const appt = (p: Partial<ScheduleAppointment>): ScheduleAppointment => ({
  id: null, day: "2026-12-07", sort: 0, title: "Monitoring", startMinute: 510, endMinute: 540, bodyHtml: "",
  userId: null, userName: null, ended: false, ...p,
});

describe("week grid", () => {
  it("assigns one agent to every upcoming appointment of a day", () => {
    const list = withKeys([
      appt({ id: "a" }), appt({ id: "b", startMinute: 570, endMinute: 720 }),
      appt({ id: "c", ended: true, userId: "old" }), appt({ id: "d", day: "2026-12-08" }),
    ]);
    const next = assignDay(list, "2026-12-07", "u1", "Agent One");
    expect(next.map((a) => a.userId)).toEqual(["u1", "u1", "old", null]);
    expect(dayAgent(next, "2026-12-07")).toBe("u1");
    expect(dayAgent(next, "2026-12-08")).toBeNull();
  });

  it("shows the template's weekdays plus days with appointments", () => {
    const list = withKeys([appt({ day: "2026-12-12" })]); // Saturday
    expect(visibleDays("2026-12-07", 0b0011111, list, false)).toEqual([
      "2026-12-07", "2026-12-08", "2026-12-09", "2026-12-10", "2026-12-11", "2026-12-12",
    ]);
    expect(visibleDays("2026-12-07", 0b0011111, [], true)).toHaveLength(7);
  });

  it("validates titles, times and the per-day cap; ended rows are not checked", () => {
    expect(validationError(withKeys([appt({ title: " " })]), 10)).toMatch(/title/);
    expect(validationError(withKeys([appt({ endMinute: 500 })]), 10)).toMatch(/after the start/);
    expect(validationError(withKeys([appt({ title: "", ended: true })]), 10)).toBeNull();
    expect(validationError(withKeys([appt({}), appt({})]), 1)).toMatch(/At most 1/);
  });

  it("builds the request in day order and trims titles", () => {
    const input = toInput(withKeys([appt({ day: "2026-12-08", title: " B " }), appt({ title: "A" })]), "Week");
    expect(input.appointments.map((a) => a.title)).toEqual(["A", "B"]);
  });

  it("finds the availability window and the clashes of one appointment", () => {
    const list = withKeys([appt({ userId: "u1" }), appt({ day: "2026-12-08", userId: "u2", startMinute: 780, endMinute: 1020 })]);
    const w = availabilityWindow(list, "UTC")!;
    expect(w.startUtc).toBe("2026-12-07T08:30:00.000Z");
    expect(w.endUtc).toBe("2026-12-08T17:00:00.000Z");
    expect(w.userIds).toEqual(["u1", "u2"]);
    const busy = new Map([["u1", [
      { startUtc: "2026-12-07T08:00:00Z", endUtc: "2026-12-07T08:45:00Z", status: "busy", subject: "Call", location: "", isPrivate: false },
      { startUtc: "2026-12-07T10:00:00Z", endUtc: "2026-12-07T11:00:00Z", status: "busy", subject: "Later", location: "", isPrivate: false },
    ]]]);
    expect(clashesFor(list[0], busy, "UTC").map((i) => i.subject)).toEqual(["Call"]);
  });

  it("knows next Monday", () => {
    expect(nextMonday("2026-12-05")).toBe("2026-12-07"); // Saturday
    expect(nextMonday("2026-12-07")).toBe("2026-12-14"); // Monday → the week after
  });
});
