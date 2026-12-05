import { isoWeekdayIndex, serverWallClockToUtcMs, shiftIsoDate } from "@/lib/dateFormat";
import type { CalendarBusyItem } from "@/lib/forms-api";
import type { ScheduleAppointment, ScheduleWeekInput } from "@/lib/calendar-schedules-api";

/// Pure helpers of the week planner grid (no clock, no network).

/** One appointment in the editor; `key` is stable while editing. */
export interface GridAppointment extends ScheduleAppointment {
  key: string;
}

let seq = 0;
export function withKeys(list: ScheduleAppointment[]): GridAppointment[] {
  return list.map((a) => ({ ...a, key: a.id ?? `new-${++seq}` }));
}

export function newAppointment(day: string, previous: GridAppointment | undefined): GridAppointment {
  const start = previous ? Math.min(previous.endMinute, 23 * 60) : 9 * 60;
  return {
    key: `new-${++seq}`, id: null, day, sort: 0, title: previous?.title ?? "", startMinute: start,
    endMinute: Math.min(start + 60, 24 * 60), bodyHtml: previous?.bodyHtml ?? "", userId: null, userName: null, ended: false,
  };
}

/** The 7 dates of the week starting on `monday`. */
export function weekDays(monday: string): string[] {
  return Array.from({ length: 7 }, (_, i) => shiftIsoDate(monday, i));
}

/** Days shown as rows: the template's weekdays plus any day holding an appointment. */
export function visibleDays(monday: string, weekdays: number, list: GridAppointment[], showAll: boolean): string[] {
  const used = new Set(list.map((a) => a.day));
  return weekDays(monday).filter((d, i) => showAll || used.has(d) || (weekdays & (1 << i)) !== 0);
}

export function byDay(list: GridAppointment[], day: string): GridAppointment[] {
  return list.filter((a) => a.day === day);
}

/** "Agent for the whole day": every appointment of the day that is not over yet. */
export function assignDay(list: GridAppointment[], day: string, userId: string | null, userName: string | null): GridAppointment[] {
  return list.map((a) => (a.day === day && !a.ended ? { ...a, userId, userName } : a));
}

/** The one agent a whole day has, or null when the day is mixed / empty. */
export function dayAgent(list: GridAppointment[], day: string): string | null {
  const ids = new Set(byDay(list, day).filter((a) => !a.ended).map((a) => a.userId));
  return ids.size === 1 ? [...ids][0] : null;
}

export function validationError(list: GridAppointment[], maxPerDay: number): string | null {
  for (const a of list) {
    if (a.ended) continue;
    if (!a.title.trim()) return "Every appointment needs a title.";
    if (!(a.endMinute > a.startMinute)) return `"${a.title}": the end must be after the start.`;
  }
  const counts = new Map<string, number>();
  for (const a of list) counts.set(a.day, (counts.get(a.day) ?? 0) + 1);
  for (const [day, n] of counts) if (n > maxPerDay) return `At most ${maxPerDay} appointments on ${day}.`;
  return null;
}

/** The request body: grid order within a day is the appointment order. */
export function toInput(list: GridAppointment[], name: string): ScheduleWeekInput {
  return {
    name,
    appointments: [...list]
      .sort((a, b) => (a.day < b.day ? -1 : a.day > b.day ? 1 : 0))
      .map((a) => ({
        id: a.id, day: a.day, title: a.title.trim(), startMinute: a.startMinute, endMinute: a.endMinute,
        bodyHtml: a.bodyHtml, userId: a.userId,
      })),
  };
}

/** Local minute on a server-local day → UTC milliseconds (server zone). */
export function wallToUtcMs(day: string, minute: number, zone: string | null): number {
  const [y, m, d] = day.split("-").map(Number);
  return serverWallClockToUtcMs(y, m, d, Math.floor(minute / 60), minute % 60, zone);
}

/** The free/busy window covering every assigned upcoming appointment. */
export function availabilityWindow(list: GridAppointment[], zone: string | null): { startUtc: string; endUtc: string; userIds: string[] } | null {
  const live = list.filter((a) => !a.ended && a.userId && a.endMinute > a.startMinute);
  if (live.length === 0) return null;
  const starts = live.map((a) => wallToUtcMs(a.day, a.startMinute, zone));
  const ends = live.map((a) => wallToUtcMs(a.day, a.endMinute, zone));
  return {
    startUtc: new Date(Math.min(...starts)).toISOString(),
    endUtc: new Date(Math.max(...ends)).toISOString(),
    userIds: [...new Set(live.map((a) => a.userId!))].sort(),
  };
}

/** The agent's busy items that overlap the appointment (advice only). */
export function clashesFor(a: GridAppointment, busy: Map<string, CalendarBusyItem[]>, zone: string | null): CalendarBusyItem[] {
  if (!a.userId || a.ended) return [];
  const start = wallToUtcMs(a.day, a.startMinute, zone);
  const end = wallToUtcMs(a.day, a.endMinute, zone);
  return (busy.get(a.userId) ?? []).filter((i) => Date.parse(i.startUtc) < end && Date.parse(i.endUtc) > start);
}

/** The Monday of next week, from today's server date. */
export function nextMonday(todayIso: string): string {
  const w = isoWeekdayIndex(todayIso) ?? 0;
  return shiftIsoDate(todayIso, 7 - w);
}
