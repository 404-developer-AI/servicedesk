import { ArrowDown, ArrowUp } from "lucide-react";
import { cn } from "@/lib/utils";
import { nf, slotColor } from "./insightsFormat";

// Building blocks shared by the Insights overviews: KPI tile, series toggle
// chips, stacked-bar segment and sortable table header.

export function Kpi({
  label,
  value,
  sub,
  swatch,
  valueSize = "number",
}: {
  label: string;
  value: string;
  sub?: string;
  swatch?: string;
  valueSize?: "number" | "text";
}) {
  return (
    <div className="glass-card flex min-w-0 flex-col gap-1 p-5">
      <span className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted-foreground">{label}</span>
      <div className="flex min-w-0 items-center gap-2">
        {swatch && <span className="h-2.5 w-2.5 shrink-0 rounded-[3px]" style={{ backgroundColor: swatch }} />}
        <span
          className={cn(
            "truncate font-semibold tracking-tight text-foreground",
            valueSize === "number" ? "text-[28px] leading-9" : "text-lg leading-9",
          )}
          style={valueSize === "number" ? { fontVariationSettings: '"opsz" 32' } : undefined}
          title={value}
        >
          {value}
        </span>
      </div>
      {sub && <span className="truncate text-xs text-muted-foreground">{sub}</span>}
    </div>
  );
}

export function SeriesToggles({
  ariaLabel,
  items,
  hidden,
  totals,
  dark,
  onToggle,
  onOnly,
  onAll,
}: {
  ariaLabel: string;
  items: ReadonlyArray<{ id: string; name: string; slot: number }>;
  hidden: Set<string>;
  /** Shown after the name; numbers are formatted as counts. */
  totals: Map<string, number | string>;
  dark: boolean;
  onToggle: (id: string) => void;
  onOnly: (id: string) => void;
  onAll: () => void;
}) {
  const anyHidden = items.some((q) => hidden.has(q.id));
  return (
    <div className="flex flex-wrap items-center gap-2" role="group" aria-label={ariaLabel}>
      {items.map((q) => {
        const on = !hidden.has(q.id);
        const color = slotColor(q.slot, dark);
        return (
          <div
            key={q.id}
            className={cn(
              "group sd-queue-chip inline-flex items-center rounded-full border text-xs transition-colors",
              on ? "border-glass bg-glass" : "border-dashed border-glass bg-transparent",
            )}
          >
            <button
              type="button"
              aria-pressed={on}
              onClick={() => onToggle(q.id)}
              className={cn(
                "inline-flex h-7 items-center gap-2 rounded-full pl-2.5 pr-2 transition-colors",
                on ? "text-foreground" : "text-muted-foreground",
              )}
            >
              <span
                className="h-2.5 w-2.5 rounded-[3px] border-2"
                style={{ backgroundColor: on ? color : "transparent", borderColor: color }}
              />
              <span className={cn("max-w-56 truncate", !on && "line-through decoration-muted-foreground/40")}>
                {q.name}
              </span>
              <span className="tabular-nums text-muted-foreground">{formatTotal(totals.get(q.id))}</span>
            </button>
            <button
              type="button"
              onClick={() => onOnly(q.id)}
              className="mr-1 hidden h-5 rounded-full px-1.5 text-[10px] font-medium uppercase tracking-wide text-muted-foreground hover:bg-glass-hover hover:text-foreground group-hover:inline-flex group-focus-within:inline-flex items-center"
              title={`Show only ${q.name}`}
            >
              Only
            </button>
          </div>
        );
      })}
      {anyHidden && (
        <button
          type="button"
          onClick={onAll}
          className="h-7 rounded-full px-2.5 text-xs font-medium text-primary hover:underline"
        >
          Show all
        </button>
      )}
    </div>
  );
}

function formatTotal(v: number | string | undefined): string {
  return typeof v === "string" ? v : nf.format(v ?? 0);
}

export type SegmentProps = {
  x?: number;
  y?: number;
  width?: number;
  height?: number;
  fill?: string;
  payload?: { top?: string } & Record<string, unknown>;
};

/// Stacked segment with a 2px surface gap above interior segments and a
/// rounded data-end on the topmost one — no borders around marks.
export function Segment({ x = 0, y = 0, width = 0, height = 0, fill, isTop }: SegmentProps & { isTop: boolean }) {
  if (!height || height <= 0 || width <= 0) return null;
  const gap = isTop ? 0 : Math.min(2, height / 2);
  const top = y + gap;
  const h = height - gap;
  if (!isTop) return <rect x={x} y={top} width={width} height={h} fill={fill} />;
  const r = Math.min(4, width / 2, h);
  const d = `M${x},${top + h} V${top + r} Q${x},${top} ${x + r},${top} H${x + width - r} Q${x + width},${top} ${x + width},${top + r} V${top + h} Z`;
  return <path d={d} fill={fill} />;
}

export function SortHeader({
  label,
  col,
  sort,
  onSort,
  align = "right",
  swatch,
  strong,
}: {
  label: string;
  col: string;
  sort: { col: string; dir: "asc" | "desc" };
  onSort: (col: string) => void;
  align?: "left" | "right";
  swatch?: string;
  strong?: boolean;
}) {
  const active = sort.col === col;
  return (
    <th
      scope="col"
      aria-sort={active ? (sort.dir === "asc" ? "ascending" : "descending") : "none"}
      className={cn("px-4 py-2.5 font-medium", align === "left" ? "text-left" : "text-right")}
    >
      <button
        type="button"
        onClick={() => onSort(col)}
        className={cn(
          "inline-flex max-w-48 items-center gap-1.5 text-[11px] uppercase tracking-[0.06em] transition-colors hover:text-foreground",
          active || strong ? "text-foreground" : "text-muted-foreground",
        )}
      >
        {swatch && <span className="h-2 w-2 shrink-0 rounded-[2px]" style={{ backgroundColor: swatch }} />}
        <span className="truncate" title={label}>{label}</span>
        {active &&
          (sort.dir === "asc" ? <ArrowUp className="h-3 w-3 shrink-0" /> : <ArrowDown className="h-3 w-3 shrink-0" />)}
      </button>
    </th>
  );
}
