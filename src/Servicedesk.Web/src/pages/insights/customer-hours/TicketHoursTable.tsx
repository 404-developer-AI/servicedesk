import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { ChevronDown, ChevronRight, Search } from "lucide-react";
import { useTheme } from "@/app/ThemeProvider";
import { Input } from "@/components/ui/input";
import { useDebounced } from "@/hooks/useDebounced";
import { colorPillStyle } from "@/lib/colorPill";
import { insightsErrorMessage } from "@/lib/insights-api";
import {
  customerHoursApi,
  type CustomerHoursFilter,
  type CustomerHoursTask,
  type CustomerHoursTicketRow,
  type Sort,
  type TicketSortKey,
} from "@/lib/customer-hours-api";
import { cn } from "@/lib/utils";
import { fmtDate, formatMinutes, nf } from "../insightsFormat";
import { SortHeader } from "../ReportParts";
import { TablePager } from "../TablePager";
import { usePageSize, usePagedFilter } from "../usePaging";
import { TicketEntries } from "./TicketEntries";

const PAGE_SIZE_KEY = "sd-insights-hours-tickets-page-size";
const COLUMNS = 9;

/// One company's tickets with time in the period: sortable, searchable on
/// number / subject, server-paged. A row unfolds into its time entries.
export function TicketHoursTable({
  filter,
  tasks,
  colorFor,
}: {
  filter: CustomerHoursFilter;
  tasks: CustomerHoursTask[];
  colorFor: (slot: number) => string;
}) {
  const [search, setSearch] = React.useState("");
  const debounced = useDebounced(search, 250);
  const [sort, setSort] = React.useState<Sort<TicketSortKey>>({ key: "total", dir: "desc" });
  const [pageSize, setPageSize] = usePageSize(PAGE_SIZE_KEY);
  const [page, setPage] = usePagedFilter(JSON.stringify([filter, debounced, sort, pageSize]));
  const [open, setOpen] = React.useState<ReadonlySet<string>>(new Set());

  const query = useQuery({
    queryKey: ["insights", "customer-hours", "tickets", filter, debounced, sort, page, pageSize],
    queryFn: () => customerHoursApi.tickets(filter, debounced, sort, (page - 1) * pageSize, pageSize),
    placeholderData: keepPreviousData,
    staleTime: 30_000,
    retry: false,
  });
  const items = query.data?.items ?? [];
  const total = query.data?.total ?? 0;
  const taskById = React.useMemo(() => new Map(tasks.map((t) => [t.id, t])), [tasks]);

  function clickSort(col: string) {
    const key = col as TicketSortKey;
    setSort((s) => (s.key === key ? { key, dir: s.dir === "asc" ? "desc" : "asc" } : { key, dir: "desc" }));
  }

  function toggle(id: string) {
    setOpen((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  const sortState = { col: sort.key, dir: sort.dir };

  return (
    <div className="glass-card overflow-hidden">
      <div className="flex flex-wrap items-center justify-between gap-3 px-5 pt-5 pb-3">
        <div>
          <h2 className="text-base font-semibold text-foreground">Tickets</h2>
          <p className="text-xs text-muted-foreground">
            {query.data ? `${nf.format(total)} ticket${total === 1 ? "" : "s"} with time in this period` : " "}
          </p>
        </div>
        <div className="relative">
          <Search className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-muted-foreground" />
          <Input
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Search number or subject"
            aria-label="Search tickets"
            maxLength={200}
            className="h-8 w-60 pl-8 text-sm"
          />
        </div>
      </div>

      {query.isLoading ? (
        <div className="space-y-2 px-5 pb-5">
          {[0, 1, 2].map((i) => (
            <div key={i} className="h-9 animate-pulse rounded-md bg-glass" />
          ))}
        </div>
      ) : query.isError ? (
        <p className="px-5 pb-5 text-sm text-muted-foreground">
          {insightsErrorMessage(query.error) ?? "The ticket list could not be loaded."}
        </p>
      ) : items.length === 0 ? (
        <p className="px-5 pb-5 text-sm text-muted-foreground">
          {debounced.trim() ? "No ticket matches this search." : "No time logged in this period."}
        </p>
      ) : (
        <>
          <div className={cn("overflow-x-auto transition-opacity", query.isPlaceholderData && "opacity-60")}>
            <table className="w-full border-collapse text-sm">
              <thead>
                <tr className="border-b border-glass">
                  <th scope="col" className="w-8" aria-label="Details" />
                  <SortHeader label="Ticket" col="number" sort={sortState} onSort={clickSort} align="left" />
                  <th scope="col" className="px-3 py-2.5 text-left text-[11px] font-medium uppercase tracking-[0.06em] text-muted-foreground">
                    Subject
                  </th>
                  <SortHeader label="Hours" col="total" sort={sortState} onSort={clickSort} strong />
                  <SortHeader label="Not invoiced" col="uninvoiced" sort={sortState} onSort={clickSort} />
                  <SortHeader label="Ticket total" col="alltime" sort={sortState} onSort={clickSort} />
                  <th scope="col" className="px-3 py-2.5 text-left text-[11px] font-medium uppercase tracking-[0.06em] text-muted-foreground">
                    Agents
                  </th>
                  <SortHeader label="Last entry" col="last" sort={sortState} onSort={clickSort} />
                  <th scope="col" className="px-4 py-2.5 text-left text-[11px] font-medium uppercase tracking-[0.06em] text-muted-foreground">
                    Status
                  </th>
                </tr>
              </thead>
              <tbody>
                {items.map((t) => (
                  <React.Fragment key={t.id}>
                    <TicketRow ticket={t} taskById={taskById} colorFor={colorFor} expanded={open.has(t.id)} onToggle={() => toggle(t.id)} />
                    {open.has(t.id) && (
                      <tr className="border-b border-glass bg-glass/40">
                        <td colSpan={COLUMNS} className="px-5 py-3">
                          <TicketEntries filter={filter} ticketId={t.id} />
                        </td>
                      </tr>
                    )}
                  </React.Fragment>
                ))}
              </tbody>
            </table>
          </div>
          <TablePager page={page} pageSize={pageSize} total={total} onPage={setPage} onPageSize={setPageSize} />
        </>
      )}
    </div>
  );
}

function TicketRow({
  ticket: t,
  taskById,
  colorFor,
  expanded,
  onToggle,
}: {
  ticket: CustomerHoursTicketRow;
  taskById: Map<string, CustomerHoursTask>;
  colorFor: (slot: number) => string;
  expanded: boolean;
  onToggle: () => void;
}) {
  const theme = useTheme();
  // Task split of the period's time, largest first, as a thin stacked bar.
  const split = Object.entries(t.taskMinutes)
    .map(([id, m]) => ({ task: taskById.get(id), m }))
    .filter((x): x is { task: CustomerHoursTask; m: number } => !!x.task && x.m > 0)
    .sort((a, b) => b.m - a.m);
  const splitTitle = split.map((x) => `${x.task.name}: ${formatMinutes(x.m)}`).join("\n");

  return (
    <tr className={cn("border-b border-glass last:border-0 hover:bg-glass-hover", expanded && "bg-glass/40")}>
      <td className="pl-3">
        <button
          type="button"
          onClick={onToggle}
          aria-expanded={expanded}
          aria-label={expanded ? "Hide time entries" : "Show time entries"}
          title={expanded ? "Hide time entries" : "Show time entries"}
          className="inline-flex h-7 w-7 items-center justify-center rounded-md text-muted-foreground hover:bg-glass-hover hover:text-foreground"
        >
          {expanded ? <ChevronDown className="h-4 w-4" /> : <ChevronRight className="h-4 w-4" />}
        </button>
      </td>
      <td className="whitespace-nowrap px-4 py-2">
        <Link
          to={"/tickets/$ticketId" as never}
          params={{ ticketId: t.id } as never}
          className="text-xs font-medium tabular-nums text-primary hover:underline"
        >
          #{t.number}
        </Link>
      </td>
      <td className="max-w-md truncate px-3 py-2 text-foreground" title={t.subject}>
        {t.subject}
      </td>
      <td className="px-4 py-2 text-right" title={splitTitle}>
        <div className="flex flex-col items-end gap-1">
          <span className="font-semibold tabular-nums text-foreground">{formatMinutes(t.minutes)}</span>
          <span className="flex h-1 w-16 overflow-hidden rounded-full bg-glass" aria-hidden>
            {split.map((x) => (
              <span key={x.task.id} style={{ width: `${(x.m / t.minutes) * 100}%`, backgroundColor: colorFor(x.task.slot) }} />
            ))}
          </span>
        </div>
      </td>
      <td className={cn("px-4 py-2 text-right tabular-nums", t.uninvoicedMinutes > 0 ? "text-foreground" : "text-muted-foreground/50")}>
        {t.uninvoicedMinutes > 0 ? formatMinutes(t.uninvoicedMinutes) : "—"}
      </td>
      <td className="px-4 py-2 text-right tabular-nums text-muted-foreground">{formatMinutes(t.allTimeMinutes)}</td>
      <td className="max-w-48 truncate px-3 py-2 text-xs text-muted-foreground" title={t.agents.join(", ")}>
        {t.agents.join(", ")}
      </td>
      <td className="whitespace-nowrap px-4 py-2 text-right text-xs tabular-nums text-muted-foreground">
        {fmtDate(t.lastEntryDate, true)}
      </td>
      <td className="whitespace-nowrap px-4 py-2">
        <span className="rounded px-2 py-0.5 text-[11px] font-medium" style={colorPillStyle(t.statusColor || "#6b7280", theme)}>
          {t.statusName}
        </span>
      </td>
    </tr>
  );
}
