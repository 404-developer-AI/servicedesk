import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { MailPlus, Pause, Play, RotateCcw, XCircle } from "lucide-react";
import { useConfirm } from "@/components/ConfirmDialog";
import { TablePager } from "@/components/TablePager";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useDebounced } from "@/hooks/useDebounced";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { formatNumber } from "@/lib/format";
import { marketingMailingKeys, marketingMailingsApi, share, type Mailing, type MailingRecipient } from "@/lib/marketing-mailings-api";
import { cn } from "@/lib/utils";
import { Notice } from "../components/MarketingNotices";
import { Chip, ListPanel, TD, TH, TableHead } from "../components/shared";
import { useMarketingMutation } from "../components/useMarketingMutation";
import { MailingLinks } from "./MailingLinks";
import { TestResults } from "./TestResults";

/// A confirmed mailing: how far it is, and what happened per recipient.
export function MailingProgress({ mailing }: { mailing: Mailing }) {
  const zone = useServerTimeZone();
  const [filter, setFilter] = React.useState("all");
  const delivered = mailing.sent - mailing.bounced;
  const filters: { id: string; label: string; count: number; share?: string }[] = [
    { id: "all", label: "Recipients", count: mailing.total },
    { id: "sent", label: "Sent", count: mailing.sent },
    { id: "waiting", label: "Waiting", count: mailing.queued },
    ...(mailing.trackOpens ? [{ id: "opened", label: "Opened (indication)", count: mailing.opened, share: share(mailing.opened, delivered) }] : []),
    ...(mailing.trackClicks ? [{ id: "clicked", label: "Clicked", count: mailing.clicked, share: share(mailing.clicked, delivered) }] : []),
    { id: "requested", label: "Ticket requested", count: mailing.requested },
    { id: "replied", label: "Answered", count: mailing.replied },
    { id: "autoreply", label: "Automatic reply", count: mailing.autoReplied },
    { id: "undelivered", label: "Undeliverable", count: mailing.bounced },
    { id: "failed", label: "Failed", count: mailing.failed },
    { id: "skipped", label: "Skipped", count: mailing.skipped },
  ];
  const done = mailing.total === 0 ? 0 : Math.round(((mailing.total - mailing.queued) / mailing.total) * 100);
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4">
      {mailing.state === "Paused" && (
        <Notice tone={mailing.pausedCode === "user" ? "info" : "danger"}>
          {mailing.pausedReason || "This mailing is paused. Nothing goes out until you resume it."}
        </Notice>
      )}
      <div className="flex flex-wrap items-center gap-3">
        <div className="min-w-48 flex-1">
          <div role="progressbar" aria-label="Progress" aria-valuenow={done} aria-valuemin={0} aria-valuemax={100} className="h-2 overflow-hidden rounded-full bg-glass-strong">
            <div className="h-full bg-primary transition-[width]" style={{ width: `${done}%` }} />
          </div>
          <p className="mt-1.5 text-xs text-muted-foreground">
            {mailing.state === "Completed" ? `Finished ${formatDateTime(mailing.completedUtc, zone)}`
              : mailing.scheduledUtc ? `Planned for ${formatDateTime(mailing.scheduledUtc, zone)}`
                : `Started ${formatDateTime(mailing.confirmedUtc, zone)}`}
            {mailing.sentBy && ` by ${mailing.sentBy}`} · {mailing.audienceLabel}
            {mailing.unsubscribed > 0 && ` · ${formatNumber(mailing.unsubscribed)} unsubscribed after this mail`}
          </p>
        </div>
        <MailingActions mailing={mailing} />
      </div>
      <div role="group" aria-label="Show recipients" className="grid grid-cols-2 gap-2 sm:grid-cols-4 xl:grid-cols-6">
        {filters.map((f) => (
          <button key={f.id} type="button" aria-pressed={filter === f.id} onClick={() => setFilter(f.id)}
            className={cn("rounded-md border px-3 py-2 text-left transition-colors",
              filter === f.id ? "border-primary/50 bg-primary/10" : "border-glass-strong bg-glass hover:bg-glass-hover")}>
            <div className="text-lg font-semibold tabular-nums text-foreground">{formatNumber(f.count)}{f.share && <span className="ml-1.5 text-xs font-normal text-muted-foreground">{f.share}</span>}</div>
            <div className="text-xs text-muted-foreground">{f.label}</div>
          </button>
        ))}
      </div>
      {mailing.testKind && <TestResults mailing={mailing} />}
      {mailing.trackClicks && <MailingLinks mailing={mailing} />}
      <Recipients key={filter} mailing={mailing} filter={filter} />
    </div>
  );
}

function MailingActions({ mailing }: { mailing: Mailing }) {
  const confirm = useConfirm();
  const change = useMarketingMutation((action: "pause" | "resume" | "cancel") => marketingMailingsApi.change(mailing.id, action), {
    failure: "Could not change the mailing.",
  });
  const retry = useMarketingMutation(() => marketingMailingsApi.retry(mailing.id), { failure: "Could not put these mails back." });
  const navigate = useNavigate();
  const resend = useMarketingMutation(() => marketingMailingsApi.resend(mailing.id), {
    failure: "Could not prepare the second mailing.",
    onDone: ({ id }) => void navigate({ to: "/marketing/mailings/$mailingId", params: { mailingId: id } }),
  });
  const busy = change.isPending || retry.isPending || resend.isPending;
  const open = mailing.state === "Active" || mailing.state === "Paused";
  const cancel = async () => {
    if (await confirm({
      title: "Stop this mailing",
      description: `${formatNumber(mailing.queued)} people who are still waiting won't get this mail. You can't start it again.`,
      confirmLabel: "Stop mailing", tone: "destructive",
    })) change.mutate("cancel");
  };
  return (
    <div className="flex flex-wrap items-center gap-2">
      {mailing.resendOfId && <Link to="/marketing/mailings/$mailingId" params={{ mailingId: mailing.resendOfId }} className="text-sm text-primary hover:underline">First mailing</Link>}
      {mailing.resentById
        ? <Link to="/marketing/mailings/$mailingId" params={{ mailingId: mailing.resentById }} className="text-sm text-primary hover:underline">Second mailing</Link>
        : mailing.state === "Completed" && mailing.trackClicks && !mailing.resendOfId && (
          <Button variant="outline" disabled={busy} onClick={() => resend.mutate(undefined)}><MailPlus className="mr-1.5 h-4 w-4" /> Mail who did not react</Button>
        )}
      {mailing.state !== "Cancelled" && mailing.failed > 0 && (
        <Button variant="outline" disabled={busy} onClick={() => retry.mutate(undefined)}><RotateCcw className="mr-1.5 h-4 w-4" /> Try failed again</Button>
      )}
      {mailing.state === "Active" && <Button variant="outline" disabled={busy} onClick={() => change.mutate("pause")}><Pause className="mr-1.5 h-4 w-4" /> Pause</Button>}
      {mailing.state === "Paused" && <Button disabled={busy} onClick={() => change.mutate("resume")}><Play className="mr-1.5 h-4 w-4" /> Resume</Button>}
      {open && <Button variant="ghost" disabled={busy} onClick={() => void cancel()}><XCircle className="mr-1.5 h-4 w-4" /> Stop</Button>}
    </div>
  );
}

const SKIP_REASONS: Record<string, string> = { blocked: "Address is blocked", opted_out: "Unsubscribed", removed: "No longer on the list" };

function result(r: MailingRecipient): { label: string; tone: "neutral" | "primary" | "danger"; detail?: string } {
  if (r.bounceKind) {
    const detail = r.bounceKind === "Address" ? "The address doesn't exist (any more)."
      : r.bounceKind === "Refused" ? "The receiving side refused this mail." : "Microsoft 365 refused to send this mail.";
    return { label: "Undeliverable", tone: "danger", detail: `${detail} (${r.bounceStatus})` };
  }
  switch (r.state) {
    case "Queued": return { label: "Waiting", tone: "neutral", detail: r.lastError || undefined };
    case "Skipped": return { label: "Skipped", tone: "neutral", detail: SKIP_REASONS[r.skipReason ?? ""] };
    case "Failed": return { label: "Failed", tone: "danger", detail: r.lastError };
    case "Cancelled": return { label: "Stopped", tone: "neutral" };
    default: return { label: r.state, tone: r.state === "Sent" ? "primary" : "neutral" };
  }
}

function Recipients({ mailing, filter }: { mailing: Mailing; filter: string }) {
  const zone = useServerTimeZone();
  const [search, setSearch] = React.useState("");
  const [page, setPage] = React.useState(1);
  const q = useDebounced(search, 300);
  React.useEffect(() => { setPage(1); }, [q]);
  const list = useQuery({
    queryKey: marketingMailingKeys.recipients(mailing.id, filter, q, page),
    queryFn: () => marketingMailingsApi.recipients(mailing.id, filter, q, page),
    placeholderData: keepPreviousData,
    refetchInterval: mailing.state === "Active" ? 10_000 : false,
  });
  const rows = list.data?.items ?? [];
  const measured = mailing.trackOpens || mailing.trackClicks;
  const total = list.data?.total ?? 0;
  const totalPages = Math.max(1, Math.ceil(total / (list.data?.pageSize ?? 50)));
  return (
    <>
      <Input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search recipient" aria-label="Search recipient" className="w-64" maxLength={200} />
      <ListPanel query={list} isEmpty={rows.length === 0} empty="No recipients here.">
        <table className="w-full text-sm">
          <TableHead><th className={TH}>Recipient</th><th className={TH}>Result</th>{measured && <th className={TH}>Read</th>}<th className={TH}>Answer</th><th className={TH}>Sent</th></TableHead>
          <tbody className="divide-y divide-glass">
            {rows.map((r) => {
              const { label, tone, detail } = result(r);
              return (
                <tr key={r.id} className="hover:bg-glass/60">
                  <td className={TD}>
                    <div className="font-medium text-foreground">{r.email}</div>
                    {r.name.trim() && <div className="text-[11px] text-muted-foreground">{r.name}</div>}
                  </td>
                  <td className={TD}><Chip tone={tone}>{label}</Chip>{detail && <div className="mt-1 text-[11px] text-muted-foreground">{detail}</div>}
                    {mailing.testKind && (r.variant || r.state === "Queued") && (
                      <div className="mt-1 text-[11px] text-muted-foreground">{r.variant ? `Version ${r.variant}` : "Waits for the winner of the A/B test"}</div>
                    )}
                  </td>
                  {measured && (
                    <td className={TD}>
                      {(r.clickedUtc ?? r.openedUtc) && (<>
                        <div>{r.clickedUtc ? "Clicked" : "Opened"}</div>
                        <div className="text-[11px] text-muted-foreground">{formatDateTime(r.clickedUtc ?? r.openedUtc, zone)}</div>
                      </>)}
                    </td>
                  )}
                  <td className={TD}>
                    {r.requestTicketId && (
                      <div><Link to="/tickets/$ticketId" params={{ ticketId: r.requestTicketId }} className="text-primary hover:underline">Requested ticket #{r.requestTicketNumber}</Link></div>
                    )}
                    {r.replyTicketId
                      ? <Link to="/tickets/$ticketId" params={{ ticketId: r.replyTicketId }} className="text-primary hover:underline">Ticket #{r.replyTicketNumber}</Link>
                      : r.repliedUtc ? "Answered" : r.autoRepliedUtc ? <span className="text-muted-foreground">Automatic reply</span> : null}
                  </td>
                  <td className={`${TD} text-muted-foreground`}>{formatDateTime(r.sentUtc, zone)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </ListPanel>
      {totalPages > 1 && <TablePager page={page} totalPages={totalPages} detail={`${formatNumber(total)} recipients`} busy={list.isFetching} onPageChange={setPage} />}
    </>
  );
}
