import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { marketingMailingKeys, marketingMailingsApi } from "@/lib/marketing-mailings-api";
import { MarketingNotices, Notice } from "./MarketingNotices";
import { ListPanel } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";
import { useMarketingStatus } from "./useMarketingStatus";

/// Mail in the marketing mailbox that needs a person: a ticket, or nothing.
export function ReviewTab() {
  const zone = useServerTimeZone();
  const navigate = useNavigate();
  const status = useMarketingStatus();
  const list = useQuery({ queryKey: marketingMailingKeys.review(), queryFn: marketingMailingsApi.review, refetchInterval: 60_000 });
  const ticket = useMarketingMutation(marketingMailingsApi.reviewTicket, {
    failure: "Could not create the ticket.",
    onDone: ({ ticketId }) => toast.success("Ticket created.", {
      action: { label: "Open", onClick: () => void navigate({ to: "/tickets/$ticketId", params: { ticketId } }) },
    }),
  });
  const dismiss = useMarketingMutation(marketingMailingsApi.reviewDismiss, { failure: "Could not remove this mail from the list." });
  const busy = ticket.isPending || dismiss.isPending;
  const rows = list.data ?? [];
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <MarketingNotices />
      {status && !status.replyQueueSet && (
        <Notice>Answers don't become tickets yet, because no queue is set. An administrator can do that under Settings → Mail → Marketing.</Notice>
      )}
      <ListPanel query={list} isEmpty={rows.length === 0}
        empty="Nothing to review. Clear answers become tickets by themselves, and automatic replies and undeliverable mail are noted with the mailing.">
        <ul className="divide-y divide-glass">
          {rows.map((r) => (
            <li key={r.id} className="flex flex-wrap items-start gap-4 px-4 py-3">
              <div className="min-w-0 flex-1 basis-80 space-y-1">
                <div className="flex flex-wrap items-baseline gap-x-2 text-sm">
                  <span className="font-medium text-foreground">{r.fromName || r.fromAddress || "Unknown sender"}</span>
                  {r.fromName && <span className="text-xs text-muted-foreground">{r.fromAddress}</span>}
                  <span className="text-xs text-muted-foreground">{formatDateTime(r.receivedUtc, zone)}</span>
                </div>
                <div className="text-sm text-foreground">{r.subject || "(no subject)"}</div>
                {r.snippet && <p className="line-clamp-2 text-xs text-muted-foreground">{r.snippet}</p>}
                <p className="text-xs text-muted-foreground">
                  {r.reason}
                  {r.mailingId && <> Mailing: <Link to="/marketing/mailings/$mailingId" params={{ mailingId: r.mailingId }} className="text-primary hover:underline">{r.mailingName}</Link></>}
                </p>
              </div>
              <div className="flex gap-2">
                <Button size="sm" variant="outline" disabled={busy || !status?.replyQueueSet} onClick={() => ticket.mutate(r.id)}>Create ticket</Button>
                <Button size="sm" variant="ghost" disabled={busy} onClick={() => dismiss.mutate(r.id)}>No action needed</Button>
              </div>
            </li>
          ))}
        </ul>
      </ListPanel>
    </div>
  );
}
