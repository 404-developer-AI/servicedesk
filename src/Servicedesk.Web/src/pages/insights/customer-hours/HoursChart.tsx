import * as React from "react";
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import type { InsightsGranularity } from "@/lib/insights-api";
import type { CustomerHoursBucket, CustomerHoursTask } from "@/lib/customer-hours-api";
import { axisLabel, bucketLabel, formatMinutes, isPartial, nf } from "../insightsFormat";
import { Segment, type SegmentProps } from "../ReportParts";

type Row = { key: string; bucket: CustomerHoursBucket; top?: string } & Record<string, unknown>;

/// Logged hours per bucket, stacked per task type. A task's colour is its
/// catalogue slot, so hiding one never repaints the others.
export function HoursChart({
  buckets,
  tasks,
  granularity,
  colorFor,
}: {
  buckets: CustomerHoursBucket[];
  /** The tasks to draw, with their index into each bucket's `minutes`. */
  tasks: Array<{ task: CustomerHoursTask; index: number }>;
  granularity: InsightsGranularity;
  colorFor: (slot: number) => string;
}) {
  const rows: Row[] = React.useMemo(
    () =>
      buckets.map((b) => {
        const row: Row = { key: b.start, bucket: b };
        for (const { task, index } of tasks) {
          const m = b.minutes[index] ?? 0;
          row[task.id] = m / 60;
          if (m > 0) row.top = task.id; // last drawn series with time = top of the stack
        }
        return row;
      }),
    [buckets, tasks],
  );
  const empty = rows.every((r) => !r.top);

  return (
    <div className="relative h-[300px]">
      <ResponsiveContainer width="100%" height="100%">
        <BarChart data={rows} margin={{ top: 8, right: 4, left: -12, bottom: 0 }} barCategoryGap="22%">
          <CartesianGrid vertical={false} stroke="hsl(var(--border))" strokeOpacity={0.7} />
          <XAxis
            dataKey="key"
            tickFormatter={(v: string) => axisLabel(v, granularity)}
            tickLine={false}
            axisLine={{ stroke: "hsl(var(--border))" }}
            tick={{ fontSize: 11, fill: "hsl(var(--muted-foreground))" }}
            interval="preserveStartEnd"
            minTickGap={18}
            tickMargin={8}
          />
          <YAxis
            allowDecimals
            tickLine={false}
            axisLine={false}
            width={44}
            tick={{ fontSize: 11, fill: "hsl(var(--muted-foreground))" }}
            tickFormatter={(v: number) => `${nf.format(Math.round(v * 10) / 10)}h`}
          />
          <Tooltip
            cursor={{ fill: "hsl(var(--foreground) / 0.05)", radius: 6 }}
            content={(props) => (
              <HoursTooltip
                active={props.active}
                row={props.payload?.[0]?.payload as Row | undefined}
                granularity={granularity}
                tasks={tasks}
                colorFor={colorFor}
              />
            )}
            isAnimationActive={false}
          />
          {tasks.map(({ task }) => (
            <Bar
              key={task.id}
              dataKey={task.id}
              name={task.name}
              stackId="hours"
              fill={colorFor(task.slot)}
              maxBarSize={36}
              isAnimationActive={false}
              shape={(props: SegmentProps) => <Segment {...props} isTop={props.payload?.top === task.id} />}
            />
          ))}
        </BarChart>
      </ResponsiveContainer>
      {empty && (
        <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
          <span className="rounded-md border border-glass bg-popover px-3 py-1.5 text-xs text-muted-foreground shadow-xs">
            No time logged in this period
          </span>
        </div>
      )}
    </div>
  );
}

function HoursTooltip({
  active,
  row,
  granularity,
  tasks,
  colorFor,
}: {
  active?: boolean;
  row?: Row;
  granularity: InsightsGranularity;
  tasks: Array<{ task: CustomerHoursTask; index: number }>;
  colorFor: (slot: number) => string;
}) {
  if (!active || !row) return null;
  const b = row.bucket;
  const lines = tasks
    .map(({ task, index }) => ({ task, m: b.minutes[index] ?? 0 }))
    .filter((l) => l.m > 0)
    .reverse(); // top of the stack first
  const total = lines.reduce((sum, l) => sum + l.m, 0);
  return (
    <div className="min-w-52 rounded-(--radius) border border-glass bg-popover p-3 text-xs text-popover-foreground shadow-md">
      <div className="mb-2 flex items-baseline justify-between gap-4">
        <span className="font-semibold">{bucketLabel(b.start, granularity)}</span>
        {isPartial(b, granularity) && <span className="text-[10px] text-muted-foreground">partial</span>}
      </div>
      {lines.length === 0 ? (
        <span className="text-muted-foreground">No time logged</span>
      ) : (
        <div className="flex flex-col gap-1">
          {lines.map(({ task, m }) => (
            <div key={task.id} className="flex items-center justify-between gap-4">
              <span className="flex min-w-0 items-center gap-2">
                <span className="h-2 w-2 shrink-0 rounded-[2px]" style={{ backgroundColor: colorFor(task.slot) }} />
                <span className="truncate text-muted-foreground">{task.name}</span>
              </span>
              <span className="tabular-nums font-medium">{formatMinutes(m)}</span>
            </div>
          ))}
          <div className="mt-1 flex items-center justify-between gap-4 border-t border-glass pt-1.5 font-semibold">
            <span>Total</span>
            <span className="tabular-nums">{formatMinutes(total)}</span>
          </div>
        </div>
      )}
    </div>
  );
}
