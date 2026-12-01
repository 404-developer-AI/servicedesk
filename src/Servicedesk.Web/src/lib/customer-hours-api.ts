// v0.1.70 — Insights → Customer hours: logged ticket time per company.
// Gated server-side by `insights_enabled` + `customer_hours_enabled`; shows
// everyone's time (not queue-scoped, like the timesheet manager overview).

import { request } from "@/lib/http";
import { downloadFile, toQuery, type InsightsGranularity, type ReportParams } from "@/lib/insights-api";

/** A company id, or "none" for tickets without a company. */
export type CompanyKey = string;
export const NO_COMPANY: CompanyKey = "none";

export type CustomerHoursFilter = {
  report: ReportParams;
  /** Empty = every task. */
  taskIds: string[];
  agentId?: string | null;
  company?: CompanyKey | null;
};

export type CustomerHoursTask = {
  id: string;
  name: string;
  archived: boolean;
  /** Fixed position in the task catalogue — picks the chart colour. */
  slot: number;
};

export type CustomerHoursBucket = {
  start: string;
  from: string;
  to: string;
  /** Aligned index-for-index with `tasks`. */
  minutes: number[];
};

export type CustomerHoursSummary = {
  from: string;
  to: string;
  granularity: InsightsGranularity;
  timeZone: string;
  today: string;
  /** Set when the request was narrowed to one company (id null = no company). */
  company: { id: string | null; name: string | null; code: string | null; isActive: boolean } | null;
  tasks: CustomerHoursTask[];
  taskMinutes: number[];
  totals: {
    minutes: number;
    uninvoicedMinutes: number;
    companies: number;
    tickets: number;
    agents: number;
    noCompanyMinutes: number;
  };
  buckets: CustomerHoursBucket[];
  agents: { id: string; name: string; minutes: number }[];
  topCompany: { id: string; name: string; minutes: number } | null;
};

export type CompanySortKey = "name" | "total" | "uninvoiced" | "tickets" | "agents" | "last" | `task:${string}`;
export type TicketSortKey = "last" | "total" | "uninvoiced" | "alltime" | "number";
export type SortDir = "asc" | "desc";
export type Sort<K extends string> = { key: K; dir: SortDir };

export type CustomerHoursCompanyRow = {
  /** null = the "No company" row. */
  id: string | null;
  name: string | null;
  code: string | null;
  isActive: boolean;
  minutes: number;
  uninvoicedMinutes: number;
  tickets: number;
  agents: number;
  lastEntryDate: string;
  /** Only the tasks with time, by task id. */
  taskMinutes: Record<string, number>;
};

export type CustomerHoursTicketRow = {
  id: string;
  number: number;
  subject: string;
  companyId: string | null;
  company: string | null;
  statusName: string;
  statusColor: string;
  statusCategory: string;
  minutes: number;
  uninvoicedMinutes: number;
  /** The ticket's whole logged time: every agent, task and date. */
  allTimeMinutes: number;
  lastEntryDate: string;
  agents: string[];
  taskMinutes: Record<string, number>;
};

export type CustomerHoursEntry = {
  id: string;
  date: string;
  startMinutes: number;
  endMinutes: number;
  minutes: number;
  agent: string;
  task: string;
  description: string;
  invoiced: boolean;
  ticketId: string;
  ticketNumber: number;
  ticketSubject: string;
  company: string | null;
};

export type Page<T> = { total: number; items: T[] };

function toFilterQuery(f: CustomerHoursFilter): URLSearchParams {
  const qs = toQuery(f.report);
  for (const id of f.taskIds) qs.append("taskIds", id);
  if (f.agentId) qs.set("agentId", f.agentId);
  if (f.company) qs.set("company", f.company);
  return qs;
}

function withPage(qs: URLSearchParams, offset: number, limit: number): URLSearchParams {
  qs.set("listOffset", String(offset));
  qs.set("limit", String(limit));
  return qs;
}

function withSearch(qs: URLSearchParams, search: string, sort: Sort<string>): URLSearchParams {
  if (search.trim()) qs.set("q", search.trim());
  qs.set("sort", sort.key);
  qs.set("dir", sort.dir);
  return qs;
}

const BASE = "/api/insights/customer-hours";

export const customerHoursApi = {
  summary: (f: CustomerHoursFilter) =>
    request<CustomerHoursSummary>("GET", `${BASE}?${toFilterQuery(f).toString()}`),

  companies: (f: CustomerHoursFilter, search: string, sort: Sort<CompanySortKey>, offset: number, limit: number) =>
    request<Page<CustomerHoursCompanyRow>>(
      "GET",
      `${BASE}/companies?${withPage(withSearch(toFilterQuery(f), search, sort), offset, limit).toString()}`,
    ),

  tickets: (f: CustomerHoursFilter, search: string, sort: Sort<TicketSortKey>, offset: number, limit: number) =>
    request<Page<CustomerHoursTicketRow>>(
      "GET",
      `${BASE}/tickets?${withPage(withSearch(toFilterQuery(f), search, sort), offset, limit).toString()}`,
    ),

  entries: (f: CustomerHoursFilter, ticketId: string, offset: number, limit: number) => {
    const qs = withPage(toFilterQuery(f), offset, limit);
    qs.set("ticketId", ticketId);
    return request<Page<CustomerHoursEntry>>("GET", `${BASE}/entries?${qs.toString()}`);
  },

  /** One row per company (with the table's search + sort). Audited server-side. */
  exportCompanies: (f: CustomerHoursFilter, search: string, sort: Sort<CompanySortKey>) => {
    const qs = withSearch(toFilterQuery(f), search, sort);
    qs.set("kind", "companies");
    return downloadFile(`${BASE}/export.csv?${qs.toString()}`, "customer-hours.csv", "text/csv");
  },

  /** Every entry behind the figures. Audited server-side. */
  exportEntries: (f: CustomerHoursFilter) => {
    const qs = toFilterQuery(f);
    qs.set("kind", "entries");
    return downloadFile(`${BASE}/export.csv?${qs.toString()}`, "customer-hours-entries.csv", "text/csv");
  },
};
