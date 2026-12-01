import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { ArrowLeft, Building2, Download, ExternalLink, Info, Loader2, X } from "lucide-react";
import { toast } from "sonner";
import { useTheme } from "@/app/ThemeProvider";
import { insightsErrorMessage, type ReportParams } from "@/lib/insights-api";
import { customerHoursApi, NO_COMPANY, type CustomerHoursFilter, type CustomerHoursSummary } from "@/lib/customer-hours-api";
import { cn } from "@/lib/utils";
import { PeriodControls } from "../InsightsControls";
import { formatMinutes, nf, periodTitle, slotColor } from "../insightsFormat";
import { Kpi, SeriesToggles } from "../ReportParts";
import type { ReportFilters } from "../useReportFilters";
import { CompanyHoursTable, type PickedCompany } from "./CompanyHoursTable";
import { HoursBreakdown } from "./HoursBreakdown";
import { HoursChart } from "./HoursChart";
import { TicketHoursTable } from "./TicketHoursTable";

/// v0.1.70 — Insights → Customer hours: the time logged on tickets, per
/// customer (the ticket's current company) and per task type. Time without a
/// ticket and absence never count. Shows everyone's time — gated by its own
/// per-user flag, enforced server-side.
export function CustomerHoursReportView({ filters }: { filters: ReportFilters }) {
  const { mode } = useTheme();
  const dark = mode === "dark";
  const colorFor = React.useCallback((slot: number) => slotColor(slot, dark), [dark]);

  const [company, setCompany] = React.useState<PickedCompany | null>(null);
  const [hidden, setHidden] = React.useState<ReadonlySet<string>>(new Set());
  const [agent, setAgent] = React.useState<{ id: string; name: string } | null>(null);
  const [exporting, setExporting] = React.useState(false);

  const { period, offset, customFrom, customTo, granularity } = filters;
  const customValid = !!customFrom && !!customTo && customFrom <= customTo;
  const report: ReportParams = {
    period,
    offset,
    from: period === "custom" ? customFrom : undefined,
    to: period === "custom" ? customTo : undefined,
    granularity,
  };

  // The task catalogue arrives with every summary; the hidden set narrows
  // the next request to the tasks still switched on.
  const [catalogue, setCatalogue] = React.useState<CustomerHoursSummary["tasks"]>([]);
  const taskIds = hidden.size === 0 ? [] : catalogue.filter((t) => !hidden.has(t.id)).map((t) => t.id);
  const filter: CustomerHoursFilter = { report, taskIds, agentId: agent?.id ?? null, company: company?.key ?? null };

  const query = useQuery({
    queryKey: ["insights", "customer-hours", "summary", filter],
    queryFn: () => customerHoursApi.summary(filter),
    placeholderData: keepPreviousData,
    enabled: period !== "custom" || customValid,
    staleTime: 30_000,
    retry: false,
  });
  // A kept-previous summary for another company would mislabel the page.
  const summary = query.data && summaryKey(query.data) === (company?.key ?? null) ? query.data : undefined;
  if (summary && summary.tasks !== catalogue && summary.tasks.length !== catalogue.length) setCatalogue(summary.tasks);

  const totals = new Map<string, number | string>();
  summary?.tasks.forEach((t, i) => totals.set(t.id, hidden.has(t.id) ? "" : formatMinutes(summary.taskMinutes[i] ?? 0)));
  // Archived tasks only show while they carry time (or are switched off).
  const chips = (summary?.tasks ?? []).filter((t, i) => !t.archived || hidden.has(t.id) || (summary?.taskMinutes[i] ?? 0) > 0);
  const drawn = (summary?.tasks ?? [])
    .map((task, index) => ({ task, index }))
    .filter(({ task, index }) => !hidden.has(task.id) && (summary?.taskMinutes[index] ?? 0) > 0);

  function toggleTask(id: string) {
    setHidden((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else if (chips.filter((t) => !next.has(t.id)).length > 1) next.add(id); // keep one on
      return next;
    });
  }

  async function exportEntries() {
    setExporting(true);
    try {
      await customerHoursApi.exportEntries(filter);
    } catch (err) {
      toast.error(insightsErrorMessage(err) ?? "Could not create the export.");
    } finally {
      setExporting(false);
    }
  }

  const errorMessage = query.isError ? insightsErrorMessage(query.error) : null;
  const refetching = query.isFetching && !!summary;

  return (
    <section className="flex flex-col gap-4" aria-labelledby="insights-customer-hours">
      {company && (
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex min-w-0 items-center gap-3">
            <button
              type="button"
              onClick={() => setCompany(null)}
              className="inline-flex h-8 items-center gap-1.5 rounded-md border border-glass bg-glass px-3 text-xs font-medium text-foreground transition-colors hover:bg-glass-hover"
            >
              <ArrowLeft className="h-3.5 w-3.5" />
              All customers
            </button>
            <div className="flex min-w-0 items-center gap-2">
              <Building2 className="h-4 w-4 shrink-0 text-primary" />
              <h2 id="insights-customer-hours" className="truncate text-lg font-semibold text-foreground">
                {company.name}
              </h2>
              {summary?.company?.code && <span className="text-sm text-muted-foreground">{summary.company.code}</span>}
              {summary?.company && !summary.company.isActive && (
                <span className="rounded border border-glass px-1.5 py-0.5 text-[10px] font-medium uppercase text-muted-foreground">
                  Inactive
                </span>
              )}
              {company.key !== NO_COMPANY && (
                <Link
                  to={"/companies/$companyId" as never}
                  params={{ companyId: company.key } as never}
                  className="inline-flex items-center gap-1 text-xs text-primary hover:underline"
                >
                  Open company <ExternalLink className="h-3 w-3" />
                </Link>
              )}
            </div>
          </div>
          <button
            type="button"
            onClick={exportEntries}
            disabled={exporting || !summary || summary.totals.minutes === 0}
            className="sd-insights-export inline-flex h-8 items-center gap-1.5 rounded-md bg-primary px-3 text-xs font-medium text-primary-foreground shadow-xs transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-50"
          >
            {exporting ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Download className="h-3.5 w-3.5" />}
            Export entries
          </button>
        </div>
      )}

      {/* ---- filter row ---------------------------------------------------- */}
      <div className="glass-card sd-insights-filters flex flex-col gap-3 p-3">
        <div className="flex flex-wrap items-center gap-3">
          <PeriodControls
            filters={filters}
            title={summary ? periodTitle(summary, period) : "…"}
            activeGranularity={summary?.granularity}
          />
          {!company && (
            <button
              type="button"
              onClick={exportEntries}
              disabled={exporting || !summary || summary.totals.minutes === 0}
              className="sd-insights-export ml-auto inline-flex h-8 items-center gap-1.5 rounded-md bg-primary px-3 text-xs font-medium text-primary-foreground shadow-xs transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-50"
            >
              {exporting ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Download className="h-3.5 w-3.5" />}
              Export entries
            </button>
          )}
        </div>
        {chips.length > 0 && (
          <div className="flex flex-wrap items-center gap-3 border-t border-glass pt-3">
            <span className="text-xs text-muted-foreground">Task types</span>
            <SeriesToggles
              ariaLabel="Task types"
              items={chips}
              hidden={hidden as Set<string>}
              totals={totals}
              dark={dark}
              onToggle={toggleTask}
              onOnly={(id) => setHidden(new Set(chips.filter((t) => t.id !== id).map((t) => t.id)))}
              onAll={() => setHidden(new Set())}
            />
            {agent && (
              <span className="inline-flex h-7 items-center gap-1.5 rounded-md border border-glass bg-glass pl-2.5 pr-1 text-xs text-foreground">
                Agent: <span className="font-medium">{agent.name}</span>
                <button
                  type="button"
                  onClick={() => setAgent(null)}
                  aria-label="Show every agent"
                  className="inline-flex h-5 w-5 items-center justify-center rounded text-muted-foreground hover:bg-glass-hover hover:text-foreground"
                >
                  <X className="h-3 w-3" />
                </button>
              </span>
            )}
          </div>
        )}
      </div>

      {period === "custom" && !customValid && (
        <p className="text-xs text-muted-foreground">Pick a start date on or before the end date.</p>
      )}
      {errorMessage && <p className="text-xs text-destructive">{errorMessage}</p>}

      {!summary ? (
        query.isError ? (
          <div className="glass-card p-6 text-sm text-muted-foreground">{errorMessage ?? "The report could not be loaded."}</div>
        ) : (
          <div className="glass-card h-[460px] animate-pulse" />
        )
      ) : (
        <div className={cn("flex flex-col gap-4 transition-opacity", refetching && "opacity-60")}>
          <KpiRow summary={summary} detail={!!company} drawn={drawn} />

          <div className="grid grid-cols-1 gap-4 xl:grid-cols-3">
            <div className="glass-card p-5 xl:col-span-2">
              <h2 id={company ? undefined : "insights-customer-hours"} className="text-base font-semibold text-foreground">
                Hours per {summary.granularity}
              </h2>
              <p className="mb-4 max-w-3xl text-xs text-muted-foreground">
                Time logged on tickets in the timesheet, by the day it was logged and stacked per task type.
              </p>
              <HoursChart buckets={summary.buckets} tasks={drawn} granularity={summary.granularity} colorFor={colorFor} />
              <p className="mt-3 flex items-start gap-1.5 text-[11px] text-muted-foreground">
                <Info className="mt-px h-3 w-3 shrink-0" />
                Only time on a ticket counts, under the ticket's current company. Absence and time without a ticket
                belong to no customer and are left out; time on deleted tickets too.
              </p>
            </div>
            <div className="flex flex-col gap-4">
              <HoursBreakdown
                title="By task type"
                items={drawn.map(({ task, index }) => ({
                  id: task.id,
                  name: task.name,
                  minutes: summary.taskMinutes[index] ?? 0,
                  color: colorFor(task.slot),
                }))}
                total={summary.totals.minutes}
                emptyText="No time logged in this period."
              />
              <HoursBreakdown
                title="By agent"
                items={summary.agents.map((a) => ({ id: a.id, name: a.name, minutes: a.minutes }))}
                total={summary.totals.minutes}
                activeId={agent?.id ?? null}
                onPick={(id) => setAgent(id ? (summary.agents.find((a) => a.id === id) ?? null) : null)}
                emptyText="No time logged in this period."
              />
            </div>
          </div>

          {company ? (
            <TicketHoursTable filter={filter} tasks={summary.tasks} colorFor={colorFor} />
          ) : (
            <CompanyHoursTable
              filter={filter}
              summary={summary}
              taskColumns={drawn.map((d) => d.task)}
              colorFor={colorFor}
              onOpen={setCompany}
            />
          )}
        </div>
      )}
    </section>
  );
}

/** Which company a summary belongs to: null = all, NO_COMPANY = without one. */
function summaryKey(s: CustomerHoursSummary): string | null {
  return s.company ? (s.company.id ?? NO_COMPANY) : null;
}

function KpiRow({
  summary,
  detail,
  drawn,
}: {
  summary: CustomerHoursSummary;
  detail: boolean;
  drawn: Array<{ task: CustomerHoursSummary["tasks"][number]; index: number }>;
}) {
  const t = summary.totals;
  const avg = t.tickets > 0 ? Math.round(t.minutes / t.tickets) : 0;
  const busiest = drawn.reduce<{ name: string; m: number } | null>((best, { task, index }) => {
    const m = summary.taskMinutes[index] ?? 0;
    return !best || m > best.m ? { name: task.name, m } : best;
  }, null);
  const notInvoiced = t.uninvoicedMinutes > 0 ? `${formatMinutes(t.uninvoicedMinutes)} not invoiced` : "everything invoiced";

  return (
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
      <Kpi label="Total hours" value={formatMinutes(t.minutes)} sub={t.minutes > 0 ? notInvoiced : "no time logged"} />
      {detail ? (
        <Kpi label="Agents" value={nf.format(t.agents)} sub="logged time for this customer" />
      ) : (
        <Kpi
          label="Customers"
          value={nf.format(t.companies)}
          sub={t.noCompanyMinutes > 0 ? `+ ${formatMinutes(t.noCompanyMinutes)} on tickets without a company` : "with logged time"}
        />
      )}
      <Kpi label="Tickets" value={nf.format(t.tickets)} sub={t.tickets > 0 ? `${formatMinutes(avg)} per ticket on average` : undefined} />
      {detail ? (
        <Kpi
          label="Main task type"
          value={busiest && busiest.m > 0 ? busiest.name : "—"}
          sub={busiest && t.minutes > 0 ? `${Math.round((busiest.m / t.minutes) * 100)}% of the time` : undefined}
          valueSize="text"
        />
      ) : (
        <Kpi
          label="Top customer"
          value={summary.topCompany?.name ?? "—"}
          sub={summary.topCompany ? formatMinutes(summary.topCompany.minutes) : undefined}
          valueSize="text"
        />
      )}
    </div>
  );
}
