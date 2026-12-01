import * as React from "react";

// Paging state of the server-paged Insights tables (see TablePager).

export const PAGE_SIZES = [10, 25, 50, 100] as const;
const DEFAULT_PAGE_SIZE = 25;

/// Per-viewer page size, remembered under `storageKey`.
export function usePageSize(storageKey: string): [number, (n: number) => void] {
  const [size, setSize] = React.useState(() => {
    try {
      const n = Number(window.localStorage.getItem(storageKey));
      return (PAGE_SIZES as readonly number[]).includes(n) ? n : DEFAULT_PAGE_SIZE;
    } catch {
      return DEFAULT_PAGE_SIZE;
    }
  });
  const change = React.useCallback(
    (n: number) => {
      try {
        window.localStorage.setItem(storageKey, String(n));
      } catch {
        // storage unavailable - the choice still applies for this visit
      }
      setSize(n);
    },
    [storageKey],
  );
  return [size, change];
}

/// A page number that belongs to one filter: a new filter (search, sort,
/// period, page size) starts again at page 1 without an effect-driven reset.
export function usePagedFilter(filterKey: string): [number, (page: number) => void] {
  const [pager, setPager] = React.useState({ key: filterKey, page: 1 });
  const page = pager.key === filterKey ? pager.page : 1;
  const goTo = React.useCallback((next: number) => setPager({ key: filterKey, page: Math.max(1, next) }), [filterKey]);
  return [page, goTo];
}
