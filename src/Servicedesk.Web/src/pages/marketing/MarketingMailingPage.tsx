import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useParams } from "@tanstack/react-router";
import { ArrowLeft, Eye, Trash2 } from "lucide-react";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { errorMessage } from "@/lib/http";
import { mailingInput, marketingMailingKeys, marketingMailingsApi, type Mailing } from "@/lib/marketing-mailings-api";
import { MailingStateChip } from "./components/MailingsTab";
import { MarketingNotices } from "./components/MarketingNotices";
import { useMarketingMutation } from "./components/useMarketingMutation";
import { MailFrame } from "./designer/MailPreview";
import { MailingDraft } from "./mailing/MailingDraft";
import { MailingProgress } from "./mailing/MailingProgress";

/// One mailing: a draft to prepare, or the progress and results after that.
export function MarketingMailingPage() {
  const { mailingId } = useParams({ strict: false }) as { mailingId: string };
  const mailing = useQuery({
    queryKey: marketingMailingKeys.detail(mailingId),
    queryFn: () => marketingMailingsApi.get(mailingId),
    refetchInterval: (q) => (q.state.data?.state === "Active" ? 5_000 : false),
  });
  if (mailing.isError && !mailing.data) {
    return (
      <div className="space-y-3 p-2">
        <p className="text-sm text-destructive">{errorMessage(mailing.error, "Could not load this mailing.")}</p>
        <Link to="/marketing" search={{ tab: "mailings" } as never} className="text-sm text-primary hover:underline">Back to the mailings</Link>
      </div>
    );
  }
  if (!mailing.data) return <div className="space-y-3"><Skeleton className="h-10 w-80" /><Skeleton className="h-96 w-full" /></div>;
  return <Content key={mailingId} mailing={mailing.data} />;
}

function Content({ mailing }: { mailing: Mailing }) {
  const navigate = useNavigate();
  const confirm = useConfirm();
  const draft = mailing.state === "Draft";
  const [name, setName] = React.useState(mailing.name);
  const [previewing, setPreviewing] = React.useState(false);
  const rename = useMarketingMutation((next: string) => marketingMailingsApi.update(mailing.id, { ...mailingInput(mailing), name: next }), { failure: "Could not change the name." });
  const remove = useMarketingMutation(() => marketingMailingsApi.remove(mailing.id), {
    success: "Draft deleted.", failure: "Could not delete the draft.",
    onDone: () => void navigate({ to: "/marketing", search: { tab: "mailings" } as never }),
  });
  const saveName = () => {
    const next = name.trim();
    if (!next) setName(mailing.name);
    else if (next !== mailing.name) rename.mutate(next);
  };
  return (
    <div className="sd-marketing-mailing flex min-h-0 w-full flex-1 flex-col gap-4">
      <header className="flex flex-wrap items-center gap-3">
        <Link to="/marketing" search={{ tab: "mailings" } as never} aria-label="Back to the mailings" className="rounded-md p-2 text-muted-foreground hover:bg-glass-hover hover:text-foreground">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        {draft ? (
          <>
            <h1 className="sr-only">Mailing</h1>
            <Input value={name} maxLength={100} aria-label="Mailing name" className="w-72 font-medium"
              onChange={(e) => setName(e.target.value)} onBlur={saveName} onKeyDown={(e) => { if (e.key === "Enter") e.currentTarget.blur(); }} />
          </>
        ) : (
          <div className="min-w-0">
            <h1 className="text-lg font-semibold text-foreground">{mailing.name}</h1>
            <p className="text-xs text-muted-foreground">{mailing.subject}</p>
          </div>
        )}
        <MailingStateChip mailing={mailing} />
        <div className="ml-auto flex gap-2">
          <Button variant="outline" disabled={draft && !mailing.templateId} onClick={() => setPreviewing(true)}><Eye className="mr-1.5 h-4 w-4" /> View mail</Button>
          {draft && (
            <Button variant="ghost" disabled={remove.isPending} onClick={async () => {
              if (await confirm({ title: "Delete draft", description: `Delete "${mailing.name}"? The template stays.`, confirmLabel: "Delete", tone: "destructive" })) remove.mutate(undefined);
            }}><Trash2 className="mr-1.5 h-4 w-4" /> Delete</Button>
          )}
        </div>
      </header>
      <MarketingNotices />
      {draft ? <div className="w-full max-w-2xl"><MailingDraft mailing={mailing} /></div> : <MailingProgress mailing={mailing} />}
      {previewing && <PreviewDialog id={mailing.id} versions={!!mailing.testKind} onClose={() => setPreviewing(false)} />}
    </div>
  );
}

function PreviewDialog({ id, versions, onClose }: { id: string; versions: boolean; onClose: () => void }) {
  const [version, setVersion] = React.useState<"A" | "B">("A");
  const preview = useQuery({ queryKey: marketingMailingKeys.preview(id, version), queryFn: () => marketingMailingsApi.preview(id, version), retry: false });
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="flex h-[85vh] w-[calc(100vw-2rem)] max-w-3xl flex-col">
        <DialogHeader>
          <DialogTitle>{preview.data?.subject || "Mail"}</DialogTitle>
          <DialogDescription>As a recipient sees it, with example names.</DialogDescription>
        </DialogHeader>
        {versions && (
          <div role="group" aria-label="Version" className="flex gap-2">
            {(["A", "B"] as const).map((v) => (
              <Button key={v} size="sm" variant={v === version ? "default" : "outline"} aria-pressed={v === version} onClick={() => setVersion(v)}>Version {v}</Button>
            ))}
          </div>
        )}
        {preview.isError
          ? <p className="text-sm text-destructive">{version === "B" ? "Version B is not ready yet." : errorMessage(preview.error, "Could not load the mail.")}</p>
          : <MailFrame html={preview.data?.html ?? ""} mobile={false} selectedId={null} onSelect={() => undefined} />}
      </DialogContent>
    </Dialog>
  );
}
