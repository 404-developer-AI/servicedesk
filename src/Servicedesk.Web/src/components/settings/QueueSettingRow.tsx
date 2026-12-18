import { useMutation, useQuery, useQueryClient, type QueryKey } from "@tanstack/react-query";
import { toast } from "sonner";
import { apiErrorMessage } from "@/lib/http";
import { settingsApi, type SettingEntry } from "@/lib/settings-api";
import { taxonomyApi } from "@/lib/taxonomy-api";

/// A setting that holds a queue id, as a choice of queues. Saves at once and
/// refreshes `invalidate`.
export function QueueSettingRow({ entry, label, hint, emptyLabel, invalidate }: {
  entry: SettingEntry | undefined;
  label: string;
  hint: string;
  emptyLabel: string;
  invalidate: ReadonlyArray<QueryKey>;
}) {
  const qc = useQueryClient();
  const queues = useQuery({ queryKey: ["taxonomy", "queues"], queryFn: () => taxonomyApi.queues.list() });
  const save = useMutation({
    mutationFn: (value: string) => settingsApi.update(entry!.key, value),
    onSuccess: () => {
      for (const queryKey of invalidate) void qc.invalidateQueries({ queryKey });
      toast.success(`${label} updated`);
    },
    onError: (err) => toast.error(apiErrorMessage(err) ?? "Save failed"),
  });
  if (!entry) return null;
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 py-3">
      <div className="min-w-0">
        <p className="text-sm font-medium">{label}</p>
        <p className="text-xs text-muted-foreground">{hint}</p>
      </div>
      <select
        value={entry.value}
        aria-label={label}
        disabled={save.isPending || queues.isLoading}
        onChange={(ev) => save.mutate(ev.target.value)}
        className="h-9 w-full max-w-xs rounded-md border border-glass bg-glass px-2 text-sm text-foreground outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
      >
        <option value="">{emptyLabel}</option>
        {(queues.data ?? []).map((q) => (
          <option key={q.id} value={q.id}>
            {q.name}
          </option>
        ))}
      </select>
    </div>
  );
}
