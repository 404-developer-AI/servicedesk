import { useEffect, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { RotateCcw } from "lucide-react";
import { Button } from "@/components/ui/button";
import { errorMessage } from "@/lib/http";
import { settingsApi, type SettingEntry } from "@/lib/settings-api";
import { cn } from "@/lib/utils";

/// Full-width multi-line editor for long text settings (the summary template
/// and its prompt) — the shared SettingField is a single-line input, which
/// would flatten the template's line breaks. Saves on blur, Reset restores the
/// registered default.
export function TextAreaSettingField({
  entry,
  label,
  hint,
  rows,
  mono,
  queryKey,
  allowEmpty = false,
}: {
  entry: SettingEntry | undefined;
  label: string;
  hint: string;
  rows: number;
  mono?: boolean;
  queryKey: readonly unknown[];
  allowEmpty?: boolean;
}) {
  const qc = useQueryClient();
  const [draft, setDraft] = useState(entry?.value ?? "");
  useEffect(() => setDraft(entry?.value ?? ""), [entry?.value]);

  const save = useMutation({
    mutationFn: (value: string) => settingsApi.update(entry!.key, value),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey });
      toast.success(`${label} updated`);
    },
    onError: (err) => {
      toast.error(errorMessage(err, `Failed to update ${label}`));
      setDraft(entry?.value ?? "");
    },
  });

  if (!entry) {
    return (
      <div className="flex items-center justify-between gap-4 py-3 text-xs text-muted-foreground/60">
        <span>{label}</span>
        <span className="italic">missing</span>
      </div>
    );
  }

  const commit = (next: string) => {
    if (next === entry.value) return;
    if (!allowEmpty && next.trim().length === 0) {
      toast.error(`${label} cannot be empty`);
      setDraft(entry.value);
      return;
    }
    save.mutate(next);
  };

  const isModified = entry.value !== entry.defaultValue;

  return (
    <div className="border-b border-glass py-3 last:border-b-0">
      <div className="mb-2 flex items-start justify-between gap-4">
        <div className="min-w-0 space-y-0.5">
          <p className="text-sm font-medium text-foreground">{label}</p>
          <p className="max-w-2xl text-xs text-muted-foreground/70">{hint}</p>
          <p className="font-mono text-[10px] uppercase tracking-wider text-muted-foreground/40">
            {entry.key}
          </p>
        </div>
        {isModified && (
          <Button
            size="sm"
            variant="ghost"
            className="h-7 shrink-0 gap-1.5 text-xs text-muted-foreground hover:text-foreground"
            disabled={save.isPending}
            onClick={() => {
              setDraft(entry.defaultValue);
              commit(entry.defaultValue);
            }}
          >
            <RotateCcw className="h-3 w-3" />
            Reset to default
          </Button>
        )}
      </div>
      <textarea
        value={draft}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => commit(draft)}
        onKeyDown={(e) => {
          if (e.key === "Escape") {
            setDraft(entry.value);
            e.currentTarget.blur();
          }
        }}
        rows={rows}
        spellCheck={!mono}
        disabled={save.isPending}
        className={cn(
          "w-full resize-y rounded-md border border-glass bg-glass px-3 py-2 text-sm text-foreground outline-hidden focus-visible:ring-2 focus-visible:ring-ring disabled:opacity-60",
          mono && "font-mono text-[13px] leading-relaxed",
        )}
      />
    </div>
  );
}
