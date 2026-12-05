import { request } from "@/lib/http";
import type { CalendarAvailability } from "@/lib/forms-api";

/// Calendar schedules — recurring weekly appointments (e.g. the daily
/// monitoring duty) planned into the agents' Outlook calendars, one week at a
/// time. Per-user flag `calendar_schedules_enabled`, enforced server-side.
/// Times of day are minutes after midnight in the server zone; days are
/// server-local calendar dates ("yyyy-MM-dd"). Weekdays: bit 0 = Monday …
/// bit 6 = Sunday.

export const WORK_WEEK = 0b0011111;

export interface ScheduleConfig {
  calendarEnabled: boolean;
  microsoftSignIn: boolean;
  maxSlotsPerTemplate: number;
  maxAppointmentsPerDay: number;
}

export interface ScheduleTemplate {
  id: string;
  name: string;
  description: string;
  weekdays: number;
  isArchived: boolean;
  version: number;
  updatedUtc: string;
  updatedByName: string | null;
  slotCount: number;
}

export interface ScheduleSlot {
  id?: string;
  title: string;
  startMinute: number;
  endMinute: number;
  bodyHtml: string;
  defaultUserId: string | null;
  defaultUserName?: string | null;
}

export interface ScheduleTemplateInput {
  name: string;
  description: string;
  weekdays: number;
  slots: Omit<ScheduleSlot, "id" | "defaultUserName">[];
  version?: number;
}

export interface ScheduleWeek {
  id: string;
  templateId: string | null;
  templateName: string | null;
  weekStart: string;
  name: string;
  version: number;
  updatedUtc: string;
  updatedByName: string | null;
  appointmentCount: number;
  unassignedCount: number;
  pendingCount: number;
  failedCount: number;
}

export type ScheduleSyncStatus = "Pending" | "Synced" | "Failed" | "CancelPending" | "Cancelled";

export interface ScheduleSync {
  status: ScheduleSyncStatus;
  lastError: string;
  webLink: string | null;
  nextAttemptUtc: string | null;
  attempts: number;
  updatedUtc: string;
}

export interface ScheduleAppointment {
  /** Null for an appointment that is not saved yet. */
  id: string | null;
  day: string;
  sort: number;
  title: string;
  startUtc?: string;
  endUtc?: string;
  startMinute: number;
  endMinute: number;
  bodyHtml: string;
  userId: string | null;
  userName: string | null;
  /** Already over (server time): history, read-only. */
  ended: boolean;
  sync?: ScheduleSync | null;
}

export interface ScheduleWeekDetail {
  week: ScheduleWeek;
  appointments: ScheduleAppointment[];
}

export interface ScheduleWeekDraft {
  templateId: string;
  templateName: string;
  weekStart: string;
  name: string;
  appointments: ScheduleAppointment[];
}

export interface ScheduleWeekInput {
  templateId?: string;
  weekStart?: string;
  name: string;
  version?: number;
  appointments: {
    id: string | null;
    day: string;
    title: string;
    startMinute: number;
    endMinute: number;
    bodyHtml: string;
    userId: string | null;
  }[];
}

export const SCHEDULES_KEY = ["calendar-schedules"] as const;
export const scheduleKeys = {
  config: () => [...SCHEDULES_KEY, "config"] as const,
  templates: () => [...SCHEDULES_KEY, "templates"] as const,
  template: (id: string) => [...SCHEDULES_KEY, "template", id] as const,
  weeks: () => [...SCHEDULES_KEY, "weeks"] as const,
  week: (id: string) => [...SCHEDULES_KEY, "week", id] as const,
  draft: (templateId: string, weekStart: string) => [...SCHEDULES_KEY, "draft", templateId, weekStart] as const,
};

const enc = encodeURIComponent;
const base = "/api/calendar-schedules";

export const schedulesApi = {
  config: () => request<ScheduleConfig>("GET", `${base}/config`),
  templates: () =>
    request<{ items: ScheduleTemplate[] }>("GET", `${base}/templates?includeArchived=true`).then((r) => r.items),
  template: (id: string) =>
    request<{ template: ScheduleTemplate; slots: ScheduleSlot[] }>("GET", `${base}/templates/${enc(id)}`),
  createTemplate: (input: ScheduleTemplateInput) => request<{ id: string }>("POST", `${base}/templates`, input),
  updateTemplate: (id: string, input: ScheduleTemplateInput) => request<{ id: string }>("PUT", `${base}/templates/${enc(id)}`, input),
  archiveTemplate: (id: string, archived: boolean) => request<void>("POST", `${base}/templates/${enc(id)}/archive`, { archived }),
  weeks: () => request<{ today: string; items: ScheduleWeek[] }>("GET", `${base}/weeks`),
  week: (id: string) => request<ScheduleWeekDetail>("GET", `${base}/weeks/${enc(id)}`),
  draft: (templateId: string, weekStart: string) =>
    request<ScheduleWeekDraft>("GET", `${base}/weeks/draft?templateId=${enc(templateId)}&weekStart=${enc(weekStart)}`),
  createWeek: (input: ScheduleWeekInput) => request<{ id: string }>("POST", `${base}/weeks`, input),
  updateWeek: (id: string, input: ScheduleWeekInput) => request<{ id: string }>("PUT", `${base}/weeks/${enc(id)}`, input),
  deleteWeek: (id: string) => request<void>("DELETE", `${base}/weeks/${enc(id)}`),
  retryWeek: (id: string) => request<{ retried: number }>("POST", `${base}/weeks/${enc(id)}/retry`),
  /** Free/busy of the week's agents; the week's own appointments are left out. */
  availability: (userIds: string[], startUtc: string, endUtc: string, weekId: string | null) => {
    const q = new URLSearchParams({ userIds: userIds.join(","), start: startUtc, end: endUtc });
    if (weekId) q.set("excludeScheduleWeekId", weekId);
    return request<CalendarAvailability>("GET", `/api/calendar/availability?${q.toString()}`);
  },
};

/** Weekday mask helpers (bit 0 = Monday). */
export function hasWeekday(mask: number, index: number): boolean {
  return (mask & (1 << index)) !== 0;
}

export function toggleWeekday(mask: number, index: number): number {
  return mask ^ (1 << index);
}
