import * as React from "react";
import { useMutation, useQueryClient, type QueryKey } from "@tanstack/react-query";
import { toast } from "sonner";
import { Input } from "@/components/ui/input";
import { apiErrorMessage } from "@/lib/http";
import { settingsApi, type SettingEntry } from "@/lib/settings-api";

const HEX = /^#[0-9a-f]{6}$/i;

/// A setting that holds a hex colour: pick it, or paste the code. Saves when
/// the field is left.
export function ColorSettingRow({ entry, queryKey, label }: { entry: SettingEntry; queryKey: QueryKey; label: string }) {
  const qc = useQueryClient();
  const [draft, setDraft] = React.useState(entry.value);
  React.useEffect(() => setDraft(entry.value), [entry.value]);
  const save = useMutation({
    mutationFn: (value: string) => settingsApi.update(entry.key, value),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey });
      toast.success(`${label} updated`);
    },
    onError: (err) => {
      toast.error(apiErrorMessage(err) ?? "Save failed");
      setDraft(entry.value);
    },
  });
  const commit = () => {
    const typed = draft.trim();
    const value = (typed.startsWith("#") ? typed : `#${typed}`).toLowerCase();
    if (!HEX.test(value)) {
      toast.error("Enter a hex colour like #007a87.");
      setDraft(entry.value);
    } else if (value !== entry.value.toLowerCase()) save.mutate(value);
    else setDraft(entry.value);
  };
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 py-3">
      <div className="min-w-0">
        <p className="text-sm font-medium">{label}</p>
        <p className="text-xs text-muted-foreground">{entry.description}</p>
      </div>
      <div className="flex items-center gap-2">
        <input type="color" value={HEX.test(draft) ? draft : entry.value} aria-label={`${label}: pick a colour`} disabled={save.isPending}
          onChange={(e) => setDraft(e.target.value)} onBlur={commit}
          className="h-9 w-11 cursor-pointer rounded-md border border-glass-strong bg-glass p-0.5" />
        <Input value={draft} maxLength={7} aria-label={`${label}: colour code`} disabled={save.isPending} className="w-28 tabular-nums"
          onChange={(e) => setDraft(e.target.value)} onBlur={commit} onKeyDown={(e) => { if (e.key === "Enter") e.currentTarget.blur(); }} />
      </div>
    </div>
  );
}
