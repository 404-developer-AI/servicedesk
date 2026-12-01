import * as React from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import type { InsightsGranularity, InsightsPeriod } from "@/lib/insights-api";
import { cn } from "@/lib/utils";
import { GRANULARITIES, GRANULARITY_LABEL, PERIODS } from "./insightsFormat";
import type { ReportFilters } from "./useReportFilters";

// Filter controls shared by every Insights overview (constants live in
// insightsFormat.ts).

export function Segmented({
  ariaLabel,
  value,
  options,
  onChange,
}: {
  ariaLabel: string;
  value: string;
  options: ReadonlyArray<{ value: string; label: string }>;
  onChange: (v: string) => void;
}) {
  return (
    <div role="radiogroup" aria-label={ariaLabel} className="sd-segmented inline-flex rounded-md border border-glass bg-glass p-0.5">
      {options.map((o) => {
        const active = o.value === value;
        return (
          <button
            key={o.value}
            type="button"
            role="radio"
            aria-checked={active}
            onClick={() => onChange(o.value)}
            className={cn(
              "h-7 rounded-[5px] px-3 text-xs font-medium transition-colors",
              active
                ? "bg-background text-foreground shadow-xs"
                : "text-muted-foreground hover:text-foreground",
            )}
          >
            {o.label}
          </button>
        );
      })}
    </div>
  );
}

export function IconButton({
  label,
  onClick,
  disabled,
  children,
}: {
  label: string;
  onClick: () => void;
  disabled?: boolean;
  children: React.ReactNode;
}) {
  return (
    <button
      type="button"
      aria-label={label}
      title={label}
      onClick={onClick}
      disabled={disabled}
      className="inline-flex h-8 w-8 items-center justify-center rounded-md border border-glass bg-glass text-muted-foreground transition-colors hover:bg-glass-hover hover:text-foreground disabled:cursor-not-allowed disabled:opacity-40"
    >
      {children}
    </button>
  );
}

export function DateInput({
  label,
  value,
  min,
  max,
  onChange,
}: {
  label: string;
  value: string;
  min?: string;
  max?: string;
  onChange: (v: string) => void;
}) {
  return (
    <input
      type="date"
      aria-label={label}
      value={value}
      min={min}
      max={max}
      onChange={(e) => onChange(e.target.value)}
      className="h-8 rounded-md border border-glass bg-glass px-2 text-sm text-foreground outline-hidden focus:border-primary/60"
    />
  );
}

/// The period row every overview starts with: period choice, ‹ › stepper (or
/// custom dates) and, when the period allows more than one, the grouping.
export function PeriodControls({
  filters,
  title,
  activeGranularity,
}: {
  filters: ReportFilters;
  /** Headline of the stepped period, e.g. "March 2031"; "…" while loading. */
  title: string;
  /** The grouping the server picked when none was chosen. */
  activeGranularity?: InsightsGranularity;
}) {
  const { period, setPeriod, offset, setOffset, customFrom, setCustomFrom, customTo, setCustomTo, granularity, setGranularity } =
    filters;
  return (
    <>
      <Segmented ariaLabel="Period" value={period} options={PERIODS} onChange={(v) => setPeriod(v as InsightsPeriod)} />
      {period !== "custom" ? (
        <div className="flex items-center gap-1">
          <IconButton label="Previous period" onClick={() => setOffset((o) => o - 1)} disabled={offset <= -120}>
            <ChevronLeft className="h-4 w-4" />
          </IconButton>
          <span className="min-w-40 px-1 text-center text-sm font-medium tabular-nums text-foreground">{title}</span>
          <IconButton label="Next period" onClick={() => setOffset((o) => Math.min(0, o + 1))} disabled={offset >= 0}>
            <ChevronRight className="h-4 w-4" />
          </IconButton>
        </div>
      ) : (
        <div className="flex items-center gap-2">
          <DateInput label="From" value={customFrom} max={customTo || undefined} onChange={setCustomFrom} />
          <span className="text-xs text-muted-foreground">to</span>
          <DateInput label="To" value={customTo} min={customFrom || undefined} onChange={setCustomTo} />
        </div>
      )}
      {GRANULARITIES[period].length > 1 && (
        <div className="flex items-center gap-2">
          <span className="text-xs text-muted-foreground">Group by</span>
          <Segmented
            ariaLabel="Group by"
            value={granularity ?? activeGranularity ?? ""}
            options={GRANULARITIES[period].map((v) => ({ value: v, label: GRANULARITY_LABEL[v] }))}
            onChange={(v) => setGranularity(v as InsightsGranularity)}
          />
        </div>
      )}
    </>
  );
}
