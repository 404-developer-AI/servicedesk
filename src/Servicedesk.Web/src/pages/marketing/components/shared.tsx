import * as React from "react";
import { cn } from "@/lib/utils";
import { CONSENT_LABELS, marketingApi, type ConsentBasis, type MarketingTag } from "@/lib/marketing-api";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { useMarketingMutation } from "./useMarketingMutation";

export function Field({ label, htmlFor, hint, children }: {
  label: string;
  htmlFor?: string;
  hint?: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <div className="space-y-1.5">
      <label htmlFor={htmlFor} className="text-xs font-medium text-muted-foreground">{label}</label>
      {children}
      {hint && <p className="text-[11px] text-muted-foreground">{hint}</p>}
    </div>
  );
}

/// The list panel with its loading, error and empty states.
export function ListPanel({ query, isEmpty, empty, children }: {
  query: { isLoading: boolean; isError: boolean };
  isEmpty: boolean;
  empty: string;
  children: React.ReactNode;
}) {
  return (
    <div className="glass-panel min-h-64 flex-1 overflow-auto">
      {query.isLoading ? (
        <div className="space-y-2 p-4">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      ) : query.isError ? (
        <p className="p-6 text-sm text-destructive">Could not load this list. Refresh to try again.</p>
      ) : isEmpty ? (
        <p className="mx-auto max-w-md p-12 text-center text-sm text-muted-foreground">{empty}</p>
      ) : children}
    </div>
  );
}

export const TH = "px-3 py-2.5 font-medium";
export const TD = "px-3 py-2.5";

export function TableHead({ children }: { children: React.ReactNode }) {
  return (
    <thead className="sticky top-0 z-10 bg-popover">
      <tr className="border-b border-glass text-left text-[11px] uppercase tracking-wider text-muted-foreground/70">{children}</tr>
    </thead>
  );
}

export function Chip({ tone = "neutral", title, children }: {
  tone?: "neutral" | "primary" | "danger";
  title?: string;
  children: React.ReactNode;
}) {
  return (
    <span
      title={title}
      className={cn(
        "inline-flex items-center rounded-md border px-1.5 py-0.5 text-[11px]",
        tone === "neutral" && "border-glass-strong bg-glass text-muted-foreground",
        tone === "primary" && "border-primary/30 bg-primary/10 text-primary",
        tone === "danger" && "border-destructive/30 bg-destructive/10 text-destructive",
      )}
    >
      {children}
    </span>
  );
}

/// Toggle buttons for a set of tags, with a field to add a new tag in place.
export function TagPicker({ tags, value, onChange, disabledIds = [], allowCreate = false, label }: {
  tags: MarketingTag[];
  value: string[];
  onChange: (ids: string[]) => void;
  /** Tags already used elsewhere (another rule of the same segment). */
  disabledIds?: string[];
  allowCreate?: boolean;
  label: string;
}) {
  const [name, setName] = React.useState("");
  const create = useMarketingMutation(marketingApi.createTag, {
    failure: "Could not add the tag.",
    onDone: (r) => { onChange([...value, r.id]); setName(""); },
  });
  const submit = () => {
    const wanted = name.trim();
    if (!wanted || create.isPending) return;
    const existing = tags.find((t) => t.name.toLowerCase() === wanted.toLowerCase());
    if (!existing) create.mutate(wanted);
    else {
      if (!value.includes(existing.id)) onChange([...value, existing.id]);
      setName("");
    }
  };
  return (
    <div role="group" aria-label={label} className="flex flex-wrap items-center gap-1.5">
      {tags.map((t) => {
        const on = value.includes(t.id);
        return (
          <button
            key={t.id}
            type="button"
            aria-pressed={on}
            disabled={!on && disabledIds.includes(t.id)}
            onClick={() => onChange(on ? value.filter((x) => x !== t.id) : [...value, t.id])}
            className={cn(
              "rounded-md border px-2 py-1 text-xs transition-colors disabled:opacity-40",
              on ? "border-primary/50 bg-primary/10 font-medium text-primary" : "border-glass-strong bg-glass text-muted-foreground hover:bg-glass-hover",
            )}
          >
            {t.name}
          </button>
        );
      })}
      {tags.length === 0 && !allowCreate && <span className="text-xs text-muted-foreground">No tags yet.</span>}
      {allowCreate && (
        <Input
          value={name}
          maxLength={60}
          aria-label="New tag"
          placeholder="New tag + Enter"
          className="h-7 w-36 text-xs"
          onChange={(e) => setName(e.target.value)}
          onKeyDown={(e) => { if (e.key === "Enter") { e.preventDefault(); submit(); } }}
        />
      )}
    </div>
  );
}

/// Why these addresses may be mailed — asked for every address and import.
export function ConsentFields({ basis, note, onBasis, onNote }: {
  basis: ConsentBasis | null;
  note: string;
  onBasis: (b: ConsentBasis) => void;
  onNote: (n: string) => void;
}) {
  return (
    <div className="grid gap-3 sm:grid-cols-2">
      <Field label="Why may you mail them?">
        <Select value={basis ?? ""} onValueChange={(v) => onBasis(v as ConsentBasis)}>
          <SelectTrigger aria-label="Why may you mail them?"><SelectValue placeholder="Choose a reason" /></SelectTrigger>
          <SelectContent>
            {(Object.keys(CONSENT_LABELS) as ConsentBasis[]).map((k) => (
              <SelectItem key={k} value={k}>{CONSENT_LABELS[k]}</SelectItem>
            ))}
          </SelectContent>
        </Select>
      </Field>
      <Field label="Note (optional)" htmlFor="sd-mk-consent-note">
        <Input id="sd-mk-consent-note" value={note} maxLength={500} onChange={(e) => onNote(e.target.value)}
          placeholder="e.g. Signed up at the open day" />
      </Field>
    </div>
  );
}
