import * as React from "react";
import { ChevronLeft, ChevronRight, ChevronsLeft, ChevronsRight } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { nf } from "./insightsFormat";
import { PAGE_SIZES } from "./usePaging";

/// Footer of a server-paged Insights table: range, per-page choice and
/// first / previous / next / last.
export function TablePager({
  page,
  pageSize,
  total,
  onPage,
  onPageSize,
}: {
  page: number;
  pageSize: number;
  total: number;
  onPage: (page: number) => void;
  onPageSize: (size: number) => void;
}) {
  const totalPages = Math.max(1, Math.ceil(total / pageSize));
  const rangeStart = total === 0 ? 0 : (page - 1) * pageSize + 1;
  const rangeEnd = Math.min(page * pageSize, total);
  const goTo = (n: number) => onPage(Math.min(Math.max(1, n), totalPages));

  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-glass px-5 py-2.5 text-xs text-muted-foreground">
      <div className="flex items-center gap-3">
        <span className="tabular-nums">
          Showing {nf.format(rangeStart)}–{nf.format(rangeEnd)} of {nf.format(total)}
        </span>
        <span className="flex items-center gap-1.5">
          <span className="text-[10px] uppercase tracking-wider">Per page</span>
          <Select value={String(pageSize)} onValueChange={(v) => onPageSize(Number(v))}>
            <SelectTrigger className="h-7 w-17 text-xs">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {PAGE_SIZES.map((n) => (
                <SelectItem key={n} value={String(n)}>
                  {n}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </span>
      </div>
      <div className="flex items-center gap-1">
        <PagerButton label="First page" onClick={() => goTo(1)} disabled={page <= 1}>
          <ChevronsLeft className="h-3.5 w-3.5" />
        </PagerButton>
        <PagerButton label="Previous page" onClick={() => goTo(page - 1)} disabled={page <= 1}>
          <ChevronLeft className="h-3.5 w-3.5" />
        </PagerButton>
        <span className="min-w-20 text-center tabular-nums text-foreground/90">
          {page} / {totalPages}
        </span>
        <PagerButton label="Next page" onClick={() => goTo(page + 1)} disabled={page >= totalPages}>
          <ChevronRight className="h-3.5 w-3.5" />
        </PagerButton>
        <PagerButton label="Last page" onClick={() => goTo(totalPages)} disabled={page >= totalPages}>
          <ChevronsRight className="h-3.5 w-3.5" />
        </PagerButton>
      </div>
    </div>
  );
}

function PagerButton({
  label,
  onClick,
  disabled,
  children,
}: {
  label: string;
  onClick: () => void;
  disabled: boolean;
  children: React.ReactNode;
}) {
  return (
    <Button
      size="sm"
      variant="ghost"
      className="h-7 w-7 p-0"
      onClick={onClick}
      disabled={disabled}
      aria-label={label}
      title={label}
    >
      {children}
    </Button>
  );
}
