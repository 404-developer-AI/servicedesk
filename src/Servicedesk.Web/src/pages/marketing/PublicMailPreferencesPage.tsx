import * as React from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, CheckCircle2, Loader2 } from "lucide-react";
import { PublicShell } from "@/components/PublicShell";
import { Button } from "@/components/ui/button";
import { ApiError, errorMessage } from "@/lib/http";
import { mailPreferencesApi, type MailPreferences } from "@/lib/marketing-api";

/// The unsubscribe page of a marketing mail. Opening it changes nothing (mail
/// scanners open every link); the recipient unsubscribes with a button. One
/// click stops everything; the checkboxes are for choosing per category.
export function PublicMailPreferencesPage({ token }: { token: string }) {
  const view = useQuery({
    queryKey: ["mail-preferences", token],
    queryFn: () => mailPreferencesApi.get(token),
    retry: false,
    refetchOnWindowFocus: false,
  });
  if (view.isLoading) {
    return (
      <PublicShell>
        <div className="flex items-center gap-3 text-muted-foreground"><Loader2 className="h-5 w-5 animate-spin" /> <span>Loading…</span></div>
      </PublicShell>
    );
  }
  if (!view.data) {
    const invalid = view.error instanceof ApiError && view.error.status === 404;
    return (
      <PublicShell>
        <div className="flex flex-col items-start gap-3">
          <AlertCircle className="h-6 w-6 text-muted-foreground" />
          <h1 className="text-xl font-semibold text-foreground">{invalid ? "This link is not valid" : "Something went wrong"}</h1>
          <p className="text-sm text-muted-foreground">
            {invalid ? "Check that you opened the complete link from the mail, or reply to the mail to unsubscribe." : "Your preferences could not be loaded. Try again in a minute."}
          </p>
        </div>
      </PublicShell>
    );
  }
  return <PublicShell><PreferencesForm token={token} data={view.data} /></PublicShell>;
}

function PreferencesForm({ token, data }: { token: string; data: MailPreferences }) {
  const qc = useQueryClient();
  const [subscribed, setSubscribed] = React.useState<string[]>(() => subscribedIds(data));
  const save = useMutation({
    mutationFn: (all: boolean) =>
      mailPreferencesApi.save(token, all, all
        // Keep the choices per category for whoever subscribes again later.
        ? data.categories.filter((c) => c.unsubscribed).map((c) => c.id)
        : data.categories.filter((c) => !subscribed.includes(c.id)).map((c) => c.id)),
    onSuccess: (next) => {
      qc.setQueryData(["mail-preferences", token], next);
      setSubscribed(subscribedIds(next));
    },
  });
  const from = data.senderName ? ` from ${data.senderName}` : "";
  const nothing = data.unsubscribedFromAll;

  return (
    <div className="sd-mail-preferences space-y-6">
      <header className="space-y-1">
        <h1 className="text-2xl font-semibold text-foreground">Mail preferences</h1>
        <p className="text-sm text-muted-foreground">For {data.email}{data.senderName && `, mail from ${data.senderName}`}</p>
      </header>

      <div role="status" aria-live="polite">
        {save.isSuccess && (
          <p className="flex items-center gap-2 text-sm font-medium text-foreground">
            <CheckCircle2 className="h-5 w-5 text-primary" />
            {nothing ? "You are unsubscribed from all marketing mail." : "Your preferences are saved."}
          </p>
        )}
        {save.isError && <p className="text-sm text-destructive">{errorMessage(save.error, "Your choice could not be saved. Try again in a minute.")}</p>}
      </div>

      {nothing ? (
        !save.isSuccess && <p className="text-sm text-foreground">You get no marketing mail{from}.</p>
      ) : (
        <Button onClick={() => save.mutate(true)} disabled={save.isPending}>Unsubscribe from all marketing mail</Button>
      )}

      {data.categories.length > 0 && (
        <form className="space-y-3 border-t border-glass pt-5" onSubmit={(e) => { e.preventDefault(); save.mutate(false); }}>
          <p className="text-sm font-medium text-foreground">{nothing ? "Changed your mind? Choose what you want to get." : "Or choose what you want to get."}</p>
          {data.categories.map((c) => (
            <label key={c.id} className="flex cursor-pointer items-start gap-3 text-sm">
              <input type="checkbox" className="mt-1" checked={subscribed.includes(c.id)}
                onChange={(e) => setSubscribed((s) => (e.target.checked ? [...s, c.id] : s.filter((x) => x !== c.id)))} />
              <span className="text-foreground">{c.name}{c.description && <span className="block text-xs text-muted-foreground">{c.description}</span>}</span>
            </label>
          ))}
          <Button type="submit" variant="outline" disabled={save.isPending || (nothing && subscribed.length === 0)}>Save my choice</Button>
        </form>
      )}

      {data.serviceCategories.length > 0 && (
        <section className="space-y-1 border-t border-glass pt-5 text-xs text-muted-foreground">
          <p>You keep getting these notices, because they are part of the service:</p>
          <ul className="list-disc pl-4">
            {data.serviceCategories.map((c) => <li key={c.name}><span className="text-foreground">{c.name}</span>{c.description && ` — ${c.description}`}</li>)}
          </ul>
        </section>
      )}
    </div>
  );
}

function subscribedIds(data: MailPreferences): string[] {
  return data.unsubscribedFromAll ? [] : data.categories.filter((c) => !c.unsubscribed).map((c) => c.id);
}
