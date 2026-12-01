import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { ChevronRight, Download, Loader2, Search } from "lucide-react";
import { toast } from "sonner";
import { Input } from "@/components/ui/input";
import { useDebounced } from "@/hooks/useDebounced";
import { insightsErrorMessage } from "@/lib/insights-api";
import {
  customerHoursApi,
  NO_COMPANY,
  type CompanySortKey,
  type CustomerHoursCompanyRow,
  type CustomerHoursFilter,
  type CustomerHoursSummary,
  type CustomerHoursTask,
  type Sort,
} from "@/lib/customer-hours-api";
import { cn } from "@/lib/utils";
import { fmtDate, formatMinutes, nf } from "../insightsFormat";
import { SortHeader } from "../ReportParts";
import { TablePager } from "../TablePager";
import { usePageSize, usePagedFilter } from "../usePaging";

const PAGE_SIZE_KEY = "sd-insights-hours-companies-page-size";

export type PickedCompany = { key: string; name: string };

/// Every company with logged time in the period: sortable on each column
/// (also per task type), searchable on name / code, server-paged. A row
/// opens that company's detail.
export function CompanyHoursTable({
  filter,
  summary,
  taskColumns,
  colorFor,
  onOpen,
}: {
  filter: CustomerHoursFilter;
  summary: CustomerHoursSummary;
  taskColumns: CustomerHoursTask[];
  colorFor: (slot: number) => string;
  onOpen: (company: PickedCompany) => void;
}) {
  const [search, setSearch] = React.useState("");
  const debounced = useDebounced(search, 250);
  const [sort, setSort] = React.useState<Sort<CompanySortKey>>({ key: "total", dir: "desc" });
  const [pageSize, setPageSize] = usePageSize(PAGE_SIZE_KEY);
  const [page, setPage] = usePagedFilter(JSON.stringify([filter, debounced, sort, pageSize]));
  const [exporting, setExporting] = React.useState(false);

  const query = useQuery({
    queryKey: ["insights", "customer-hours", "companies", filter, debounced, sort, page, pageSize],
    queryFn: () => customerHoursApi.companies(filter, debounced, sort, (page - 1) * pageSize, pageSize),
    placeholderData: keepPreviousData,
    staleTime: 30_000,
    retry: false,
  });
  const items = query.data?.items ?? [];
  const total = query.data?.total ?? 0;

  function clickSort(col: string) {
    const key = col as CompanySortKey;
    setSort((s) => (s.key === key ? { key, dir: s.dir === "asc" ? "desc" : "asc" } : { key, dir: key === "name" ? "asc" : "desc" }));
  }

  async function exportCsv() {
    setExporting(true);
    try {
      await customerHoursApi.exportCompanies(filter, debounced, sort);
    } catch (err) {
      toast.error(insightsErrorMessage(err) ?? "Could not create the export.");
    } finally {
      setExporting(false);
    }
  }

  const sortState = { col: sort.key, dir: sort.dir };
  const t = summary.totals;

  return (
    <div className="glass-card overflow-hidden">
      <div className="flex flex-wrap items-center justify-between gap-3 px-5 pt-5 pb-3">
        <div>
          <h2 className="text-base font-semibold text-foreground">Customers</h2>
          <p className="text-xs text-muted-foreground">Click a customer to see its tickets and time entries.</p>
        </div>
        <div className="flex items-center gap-2">
          <div className="relative">
            <Search className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-muted-foreground" />
            <Input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search name or code"
              aria-label="Search customers"
              maxLength={200}
              className="h-8 w-56 pl-8 text-sm"
            />
          </div>
          <button
            type="button"
            onClick={exportCsv}
            disabled={exporting || total === 0}
            className="sd-insights-export inline-flex h-8 items-center gap-1.5 rounded-md border border-glass bg-glass px-3 text-xs font-medium text-foreground transition-colors hover:bg-glass-hover disabled:cursor-not-allowed disabled:opacity-50"
          >
            {exporting ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Download className="h-3.5 w-3.5" />}
            Export CSV
          </button>
        </div>
      </div>

      {query.isLoading ? (
        <div className="space-y-2 px-5 pb-5">
          {[0, 1, 2, 3].map((i) => (
            <div key={i} className="h-9 animate-pulse rounded-md bg-glass" />
          ))}
        </div>
      ) : query.isError ? (
        <p className="px-5 pb-5 text-sm text-muted-foreground">
          {insightsErrorMessage(query.error) ?? "The customer list could not be loaded."}
        </p>
      ) : items.length === 0 ? (
        <p className="px-5 pb-5 text-sm text-muted-foreground">
          {debounced.trim() ? "No customer matches this search." : "No time logged on customer tickets in this period."}
        </p>
      ) : (
        <>
          <div className={cn("overflow-x-auto transition-opacity", query.isPlaceholderData && "opacity-60")}>
            <table className="w-full border-collapse text-sm">
              <thead>
                <tr className="border-b border-glass">
                  <SortHeader label="Customer" col="name" sort={sortState} onSort={clickSort} align="left" />
                  <SortHeader label="Total" col="total" sort={sortState} onSort={clickSort} strong />
                  {taskColumns.map((task) => (
                    <SortHeader
                      key={task.id}
                      label={task.name}
                      col={`task:${task.id}`}
                      sort={sortState}
                      onSort={clickSort}
                      swatch={colorFor(task.slot)}
                    />
                  ))}
                  <SortHeader label="Not invoiced" col="uninvoiced" sort={sortState} onSort={clickSort} />
                  <SortHeader label="Tickets" col="tickets" sort={sortState} onSort={clickSort} />
                  <SortHeader label="Agents" col="agents" sort={sortState} onSort={clickSort} />
                  <SortHeader label="Last entry" col="last" sort={sortState} onSort={clickSort} />
                  <th scope="col" className="w-8" aria-label="Open" />
                </tr>
              </thead>
              <tbody>
                {items.map((row) => (
                  <CompanyRow key={row.id ?? NO_COMPANY} row={row} taskColumns={taskColumns} onOpen={onOpen} />
                ))}
              </tbody>
              {!debounced.trim() && (
                <tfoot>
                  <tr className="sd-insights-total-row border-t border-glass bg-glass font-semibold text-foreground">
                    <td className="px-4 py-2.5 text-left text-xs uppercase tracking-[0.06em] text-muted-foreground">
                      All customers
                    </td>
                    <td className="px-4 py-2.5 text-right tabular-nums">{formatMinutes(t.minutes)}</td>
                    {taskColumns.map((task) => (
                      <td key={task.id} className="px-4 py-2.5 text-right tabular-nums">
                        {formatMinutes(summary.taskMinutes[summary.tasks.findIndex((x) => x.id === task.id)] ?? 0)}
                      </td>
                    ))}
                    <td className="px-4 py-2.5 text-right tabular-nums">{formatMinutes(t.uninvoicedMinutes)}</td>
                    <td className="px-4 py-2.5 text-right tabular-nums">{nf.format(t.tickets)}</td>
                    <td className="px-4 py-2.5 text-right tabular-nums">{nf.format(t.agents)}</td>
                    <td colSpan={2} />
                  </tr>
                </tfoot>
              )}
            </table>
          </div>
          <TablePager page={page} pageSize={pageSize} total={total} onPage={setPage} onPageSize={setPageSize} />
        </>
      )}
    </div>
  );
}

function CompanyRow({
  row,
  taskColumns,
  onOpen,
}: {
  row: CustomerHoursCompanyRow;
  taskColumns: CustomerHoursTask[];
  onOpen: (company: PickedCompany) => void;
}) {
  const name = row.name ?? "No company";
  const open = () => onOpen({ key: row.id ?? NO_COMPANY, name });
  return (
    <tr
      className="group cursor-pointer border-b border-glass last:border-0 hover:bg-glass-hover"
      onClick={open}
    >
      <td className="max-w-72 px-4 py-2">
        <button
          type="button"
          onClick={(e) => {
            e.stopPropagation();
            open();
          }}
          className="flex min-w-0 flex-col items-start text-left"
        >
          <span className={cn("truncate font-medium", row.id ? "text-foreground" : "text-muted-foreground")} title={name}>
            {name}
          </span>
          <span className="truncate text-[11px] text-muted-foreground">
            {row.id ? row.code : "Tickets without a company"}
            {row.id && !row.isActive && " · inactive"}
          </span>
        </button>
      </td>
      <td className="px-4 py-2 text-right font-semibold tabular-nums text-foreground">{formatMinutes(row.minutes)}</td>
      {taskColumns.map((task) => {
        const m = row.taskMinutes[task.id] ?? 0;
        return (
          <td key={task.id} className={cn("px-4 py-2 text-right tabular-nums", m > 0 ? "text-foreground" : "text-muted-foreground/50")}>
            {m > 0 ? formatMinutes(m) : "—"}
          </td>
        );
      })}
      <td className={cn("px-4 py-2 text-right tabular-nums", row.uninvoicedMinutes > 0 ? "text-foreground" : "text-muted-foreground/50")}>
        {row.uninvoicedMinutes > 0 ? formatMinutes(row.uninvoicedMinutes) : "—"}
      </td>
      <td className="px-4 py-2 text-right tabular-nums text-muted-foreground">{nf.format(row.tickets)}</td>
      <td className="px-4 py-2 text-right tabular-nums text-muted-foreground">{nf.format(row.agents)}</td>
      <td className="whitespace-nowrap px-4 py-2 text-right text-xs tabular-nums text-muted-foreground">
        {fmtDate(row.lastEntryDate, true)}
      </td>
      <td className="pr-3 text-muted-foreground">
        <ChevronRight className="h-4 w-4 opacity-0 transition-opacity group-hover:opacity-100" />
      </td>
    </tr>
  );
}
