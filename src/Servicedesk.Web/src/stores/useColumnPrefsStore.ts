import { create } from "zustand";
import { preferencesApi } from "@/lib/preferences-api";

const FALLBACK_COLUMNS = [
  "number",
  "subject",
  "requester",
  "companyName",
  "queueName",
  "statusName",
  "priorityName",
  "assigneeEmail",
  "updatedUtc",
];

type ColumnPrefsState = {
  visibleColumns: string[];
  source: "user-view" | "view" | "user" | "default" | "fallback";
  activeViewId: string | null;
  loaded: boolean;
  /// v0.1.18 — the active view locks its column layout: the picker is
  /// hidden and every mutation below is a no-op (the server refuses too).
  locked: boolean;
  setVisibleColumns: (columns: string[]) => void;
  toggleColumn: (column: string) => void;
  resetToDefaults: () => void;
  loadFromServer: (viewId?: string) => Promise<void>;
  setActiveView: (viewId: string | null) => void;
};

function saveToServer(columns: string[], viewId: string | null) {
  preferencesApi.saveColumns(columns.join(","), viewId ?? undefined).catch(() => {});
}

export const useColumnPrefsStore = create<ColumnPrefsState>()((set, get) => ({
  visibleColumns: [...FALLBACK_COLUMNS],
  source: "fallback",
  activeViewId: null,
  loaded: false,
  locked: false,

  setVisibleColumns: (columns) => {
    if (get().locked) return;
    const viewId = get().activeViewId;
    set({ visibleColumns: columns, source: viewId ? "user-view" : "user" });
    saveToServer(columns, viewId);
  },

  toggleColumn: (column) => {
    const { visibleColumns, activeViewId, locked } = get();
    if (locked) return;
    const next = visibleColumns.includes(column)
      ? visibleColumns.filter((c) => c !== column)
      : [...visibleColumns, column];
    set({ visibleColumns: next, source: activeViewId ? "user-view" : "user" });
    saveToServer(next, activeViewId);
  },

  resetToDefaults: () => {
    if (get().locked) return;
    const viewId = get().activeViewId;
    preferencesApi.resetColumns(viewId ?? undefined).then(async () => {
      try {
        const pref = await preferencesApi.getColumns(viewId ?? undefined);
        const cols = pref.columns.split(",").map((c) => c.trim()).filter(Boolean);
        set({
          visibleColumns: cols.length > 0 ? cols : [...FALLBACK_COLUMNS],
          source: pref.source,
        });
      } catch {
        set({ visibleColumns: [...FALLBACK_COLUMNS], source: "fallback" });
      }
    }).catch(() => {});
  },

  loadFromServer: async (viewId?: string) => {
    // A load for a view the agent already left must not land: the ticket list
    // waits for `loaded` + the matching `activeViewId`, and a late answer for
    // the previous view would otherwise set the wrong columns.
    const stale = () => get().activeViewId !== (viewId ?? null);
    try {
      const pref = await preferencesApi.getColumns(viewId);
      if (stale()) return;
      const cols = pref.columns.split(",").map((c) => c.trim()).filter(Boolean);
      set({
        visibleColumns: cols.length > 0 ? cols : [...FALLBACK_COLUMNS],
        source: pref.source,
        activeViewId: viewId ?? null,
        loaded: true,
        locked: pref.locked === true,
      });
    } catch {
      if (!stale()) set({ loaded: true });
    }
  },

  setActiveView: (viewId: string | null) => {
    const next = viewId ?? null;
    // Also (re)load while not loaded yet — e.g. signed in after the app booted,
    // when bootstrap had nothing to load: the ticket list waits for `loaded`.
    if (get().activeViewId === next && get().loaded) return;
    set({ activeViewId: next, loaded: false });
    get().loadFromServer(viewId ?? undefined);
  },
}));

export { FALLBACK_COLUMNS as DEFAULT_COLUMNS };
