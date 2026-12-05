import { describe, expect, it } from "vitest";
import {
  formatDate,
  formatDateMedium,
  formatDateTime,
  formatDateTimeMedium,
  formatDayMonthTime,
  formatMonthYear,
  formatTime,
  serverWallClockParts,
  serverWallClockToUtcMs,
  shiftMonth,
  formatWeekdayDay,
  isoWeekNumber,
  isoWeekStart,
  isoWeekdayIndex,
  shiftIsoDate,
} from "@/lib/dateFormat";

const BRU = "Europe/Brussels";

describe("formatDateTime", () => {
  it("converts a UTC instant to Brussels summer time (+2)", () => {
    expect(formatDateTime("2026-10-07T18:52:00Z", BRU)).toBe("07/10/2026 - 20:52");
  });

  it("converts a UTC instant to Brussels winter time (+1)", () => {
    expect(formatDateTime("2026-12-07T18:52:00Z", BRU)).toBe("07/12/2026 - 19:52");
  });

  it("appends seconds on request", () => {
    expect(formatDateTime("2026-10-07T18:52:05Z", BRU, true)).toBe("07/10/2026 - 20:52:05");
  });

  it("rolls the date over across midnight", () => {
    expect(formatDateTime("2026-10-07T22:30:00Z", BRU)).toBe("08/10/2026 - 00:30");
  });

  it("returns the fallback for null, empty and invalid input", () => {
    expect(formatDateTime(null, BRU)).toBe("—");
    expect(formatDateTime("", BRU)).toBe("—");
    expect(formatDateTime("not a date", BRU)).toBe("—");
    expect(formatDateTime(undefined, BRU, false, "never")).toBe("never");
  });

  it("does not throw on an unknown zone id", () => {
    expect(() => formatDateTime("2026-10-07T18:52:00Z", "Mars/Olympus")).not.toThrow();
    expect(formatDateTime("2026-10-07T18:52:00Z", "Mars/Olympus")).toMatch(/^\d{2}\/\d{2}\/\d{4} - \d{2}:\d{2}$/);
  });
});

describe("date-only values", () => {
  it.each([BRU, "America/Los_Angeles", "Pacific/Auckland"])("are not shifted in %s", (zone) => {
    expect(formatDate("2026-10-07", zone)).toBe("07/10/2026");
    expect(formatDateMedium("2026-10-07", zone)).toBe("07 Oct 2026");
  });
});

describe("other formatters", () => {
  it("formatDate uses the zone-local calendar day", () => {
    expect(formatDate("2026-10-07T22:30:00Z", BRU)).toBe("08/10/2026");
  });

  it("formatDateMedium uses English month abbreviations", () => {
    expect(formatDateMedium("2027-03-23T12:00:00Z", BRU)).toBe("23 Mar 2027");
    expect(formatDateMedium("2026-10-07T12:00:00Z", BRU)).toBe("07 Oct 2026");
  });

  it("formatDateTimeMedium and formatDayMonthTime", () => {
    expect(formatDateTimeMedium("2026-10-07T18:52:00Z", BRU)).toBe("07 Oct 2026, 20:52");
    expect(formatDayMonthTime("2026-10-07T18:52:00Z", BRU)).toBe("07 Oct, 20:52");
  });

  it("formatTime", () => {
    expect(formatTime("2026-10-07T18:52:05Z", BRU)).toBe("20:52");
    expect(formatTime("2026-10-07T18:52:05Z", BRU, true)).toBe("20:52:05");
  });

  it("formatMonthYear takes a 1-based month", () => {
    expect(formatMonthYear(2026, 10)).toBe("October 2026");
    expect(formatMonthYear(2027, 1)).toBe("January 2027");
  });
});

// v0.1.44 — the pending-till picker converts with the offset of the picked
// date, not today's: 13/10 "08:00" picked in winter must stay 08:00 local.
describe("serverWallClockToUtcMs", () => {
  it("uses summer time for a summer date", () => {
    expect(new Date(serverWallClockToUtcMs(2026, 10, 13, 8, 0, BRU)).toISOString()).toBe("2026-10-13T06:00:00.000Z");
  });

  it("uses winter time for a winter date", () => {
    expect(new Date(serverWallClockToUtcMs(2026, 11, 3, 8, 0, BRU)).toISOString()).toBe("2026-11-03T07:00:00.000Z");
  });

  it("handles the fall-back day itself", () => {
    // 25/10/2026: clocks go back at 03:00 → 08:00 is already +1.
    expect(new Date(serverWallClockToUtcMs(2026, 10, 25, 8, 0, BRU)).toISOString()).toBe("2026-10-25T07:00:00.000Z");
  });

  it("round-trips through serverWallClockParts", () => {
    const ms = serverWallClockToUtcMs(2027, 3, 29, 8, 30, BRU);
    expect(serverWallClockParts(ms, BRU)).toMatchObject({ y: 2027, m: 3, d: 29, hh: 8, mi: 30 });
  });
});

describe("shiftMonth", () => {
  it("steps within a year and rolls over the year boundary", () => {
    expect(shiftMonth({ year: 2026, month: 5 }, 1)).toEqual({ year: 2026, month: 6 });
    expect(shiftMonth({ year: 2026, month: 12 }, 1)).toEqual({ year: 2027, month: 1 });
    expect(shiftMonth({ year: 2026, month: 1 }, -1)).toEqual({ year: 2025, month: 12 });
  });

  it("handles steps of more than one month", () => {
    expect(shiftMonth({ year: 2027, month: 1 }, -2)).toEqual({ year: 2026, month: 11 });
    expect(shiftMonth({ year: 2026, month: 11 }, 14)).toEqual({ year: 2028, month: 1 });
    expect(shiftMonth({ year: 2026, month: 3 }, -27)).toEqual({ year: 2023, month: 12 });
  });
});

describe("calendar dates", () => {
  it("knows the weekday and the Monday of a date", () => {
    expect(isoWeekdayIndex("2026-12-07")).toBe(0); // Monday
    expect(isoWeekdayIndex("2026-12-13")).toBe(6); // Sunday
    expect(isoWeekStart("2026-12-10")).toBe("2026-12-07");
    expect(isoWeekStart("2026-12-07")).toBe("2026-12-07");
  });

  it("shifts across months and years", () => {
    expect(shiftIsoDate("2026-12-28", 7)).toBe("2027-01-04");
    expect(shiftIsoDate("2027-03-01", -1)).toBe("2027-02-28");
  });

  it("formats a day label and the ISO week", () => {
    expect(formatWeekdayDay("2026-12-07")).toBe("Mon 07 Dec");
    expect(isoWeekNumber("2026-12-07")).toBe(50);
    expect(isoWeekNumber("2027-01-01")).toBe(53);
  });
});
