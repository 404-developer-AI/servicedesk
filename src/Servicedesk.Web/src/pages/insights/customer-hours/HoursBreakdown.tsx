import { X } from "lucide-react";
import { cn } from "@/lib/utils";
import { formatMinutes } from "../insightsFormat";

export type BreakdownItem = {
  id: string;
  name: string;
  minutes: number;
  /** Bar colour; neutral primary when absent. */
  color?: string;
};

/// A ranked list of hours with a share bar per row — "By task type" and
/// "By agent". Clicking a row narrows the whole report to it; the active
/// row offers a clear button.
export function HoursBreakdown({
  title,
  items,
  total,
  activeId,
  onPick,
  emptyText,
}: {
  title: string;
  items: BreakdownItem[];
  total: number;
  activeId?: string | null;
  onPick?: (id: string | null) => void;
  emptyText: string;
}) {
  const top = Math.max(0, ...items.map((i) => i.minutes));
  return (
    <div className="glass-card flex min-w-0 flex-col gap-3 p-5">
      <h3 className="text-sm font-semibold text-foreground">{title}</h3>
      {items.length === 0 ? (
        <p className="text-xs text-muted-foreground">{emptyText}</p>
      ) : (
        <ul className="flex flex-col gap-1">
          {items.map((item) => {
            const pct = top > 0 ? Math.max(item.minutes > 0 ? 3 : 0, (item.minutes / top) * 100) : 0;
            const share = total > 0 ? Math.round((item.minutes / total) * 100) : 0;
            const active = activeId === item.id;
            const content = (
              <>
                <div className="flex min-w-0 items-baseline justify-between gap-3">
                  <span className="flex min-w-0 items-center gap-2">
                    {item.color && (
                      <span className="h-2.5 w-2.5 shrink-0 rounded-[3px]" style={{ backgroundColor: item.color }} />
                    )}
                    <span className="truncate text-xs text-foreground" title={item.name}>
                      {item.name}
                    </span>
                  </span>
                  <span className="flex shrink-0 items-baseline gap-2">
                    <span className="text-[11px] tabular-nums text-muted-foreground">{share}%</span>
                    <span className="text-sm font-semibold tabular-nums text-foreground">{formatMinutes(item.minutes)}</span>
                  </span>
                </div>
                <div className="h-1.5 overflow-hidden rounded-full bg-glass">
                  <div
                    className={cn("h-full rounded-full", !item.color && "bg-primary")}
                    style={{ width: `${pct}%`, backgroundColor: item.color }}
                  />
                </div>
              </>
            );
            return (
              <li key={item.id}>
                {onPick ? (
                  <div className="flex items-center gap-1">
                    <button
                      type="button"
                      onClick={() => onPick(active ? null : item.id)}
                      aria-pressed={active}
                      title={active ? "Show everyone again" : `Show only ${item.name}`}
                      className={cn(
                        "flex min-w-0 flex-1 flex-col gap-1 rounded-md px-2 py-1.5 text-left transition-colors hover:bg-glass-hover",
                        active && "bg-glass",
                      )}
                    >
                      {content}
                    </button>
                    {active && (
                      <button
                        type="button"
                        onClick={() => onPick(null)}
                        aria-label="Clear this filter"
                        title="Clear this filter"
                        className="inline-flex h-7 w-7 shrink-0 items-center justify-center rounded-md text-muted-foreground hover:bg-glass-hover hover:text-foreground"
                      >
                        <X className="h-3.5 w-3.5" />
                      </button>
                    )}
                  </div>
                ) : (
                  <div className="flex flex-col gap-1 px-2 py-1.5">{content}</div>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}
