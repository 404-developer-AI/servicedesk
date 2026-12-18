import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { useServerNowMs, useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { formatNumber } from "@/lib/format";
import { marketingMailingKeys, marketingMailingsApi, share, type Mailing } from "@/lib/marketing-mailings-api";
import { MarketingNotices } from "./MarketingNotices";
import { MarketingOverview } from "./MarketingOverview";
import { Chip, Field, ListPanel, TD, TH, TableHead } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

export function MailingStateChip({ mailing }: { mailing: Mailing }) {
  const now = useServerNowMs();
  const waits = mailing.state === "Active" && !!mailing.scheduledUtc && now !== null && Date.parse(mailing.scheduledUtc) > now;
  const label = waits ? "Scheduled" : mailing.state === "Active" ? "Sending" : mailing.state === "Completed" ? "Sent" : mailing.state;
  return <Chip tone={mailing.state === "Paused" ? "danger" : mailing.state === "Active" ? "primary" : "neutral"}>{label}</Chip>;
}

export function MailingsTab() {
  const zone = useServerTimeZone();
  const [creating, setCreating] = React.useState(false);
  const list = useQuery({
    queryKey: marketingMailingKeys.list(),
    queryFn: marketingMailingsApi.list,
    refetchInterval: (q) => (q.state.data?.some((m) => m.state === "Active") ? 15_000 : false),
  });
  const rows = list.data ?? [];
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div><Button onClick={() => setCreating(true)}><Plus className="mr-1.5 h-4 w-4" /> New mailing</Button></div>
      <MarketingNotices />
      {rows.length > 0 && <MarketingOverview mailings={rows} />}
      <ListPanel query={list} isEmpty={rows.length === 0} empty="No mailings yet. A mailing sends one template to everyone on the list or to a segment.">
        <table className="w-full text-sm">
          <TableHead>
            <th className={TH}>Mailing</th><th className={TH}>State</th><th className={TH}>Sent</th>
            <th className={TH} title="An indication: many mail programs hide or load images by themselves">Opened</th><th className={TH}>Clicked</th>
            <th className={TH}>Answers</th><th className={TH}>Requests</th><th className={TH}>Unsubscribed</th><th className={TH}>Undeliverable</th><th className={TH}>When</th>
          </TableHead>
          <tbody className="divide-y divide-glass">
            {rows.map((m) => {
              const draft = m.state === "Draft";
              const delivered = m.sent - m.bounced;
              const to = m.audienceLabel || (m.audience === "Everyone" ? "Everyone on the list" : "");
              return (
                <tr key={m.id} className="hover:bg-glass/60">
                  <td className={TD}>
                    <Link to="/marketing/mailings/$mailingId" params={{ mailingId: m.id }} className="font-medium text-foreground hover:text-primary">{m.name}</Link>
                    <div className="text-[11px] text-muted-foreground">{[m.subject, to].filter(Boolean).join(" · ")}</div>
                  </td>
                  <td className={TD}><MailingStateChip mailing={m} /></td>
                  <td className={`${TD} tabular-nums`}>{draft ? "—" : `${formatNumber(m.sent)} of ${formatNumber(m.total)}`}</td>
                  <td className={`${TD} tabular-nums`}>{draft || !m.trackOpens ? "—" : share(m.opened, delivered)}</td>
                  <td className={`${TD} tabular-nums`}>{draft || !m.trackClicks ? "—" : share(m.clicked, delivered)}</td>
                  <td className={`${TD} tabular-nums`}>{draft ? "—" : formatNumber(m.replied)}</td>
                  <td className={`${TD} tabular-nums`}>{draft ? "—" : formatNumber(m.requested)}</td>
                  <td className={`${TD} tabular-nums`}>{draft ? "—" : formatNumber(m.unsubscribed)}</td>
                  <td className={`${TD} tabular-nums`}>{draft ? "—" : formatNumber(m.bounced)}</td>
                  <td className={`${TD} text-muted-foreground`}>{formatDateTime(m.scheduledUtc ?? m.confirmedUtc ?? m.updatedUtc, zone)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </ListPanel>
      {creating && <NewMailingDialog onClose={() => setCreating(false)} />}
    </div>
  );
}

function NewMailingDialog({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate();
  const [name, setName] = React.useState("");
  const create = useMarketingMutation(
    () => marketingMailingsApi.create({ name: name.trim(), templateId: null, audience: "Everyone", segmentId: null }),
    { failure: "Could not create the mailing.", onDone: ({ id }) => void navigate({ to: "/marketing/mailings/$mailingId", params: { mailingId: id } }) },
  );
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-w-md">
        <DialogHeader>
          <DialogTitle>New mailing</DialogTitle>
          <DialogDescription>Nothing is sent yet. You choose the template and the recipients next.</DialogDescription>
        </DialogHeader>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (name.trim()) create.mutate(undefined); }}>
          <Field label="Name" htmlFor="sd-mk-mailing-name" hint="Only you and your colleagues see this name.">
            <Input id="sd-mk-mailing-name" autoFocus value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
          </Field>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={!name.trim() || create.isPending}>Create</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
