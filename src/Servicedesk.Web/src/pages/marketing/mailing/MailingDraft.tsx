import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { CalendarClock, Send } from "lucide-react";
import { PendingTillField } from "@/components/PendingTillField";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { formatNumber } from "@/lib/format";
import { errorMessage } from "@/lib/http";
import { marketingApi, marketingKeys } from "@/lib/marketing-api";
import { mailingInput, marketingMailingKeys, marketingMailingsApi, type Mailing, type MailingCheck, type MailingInput } from "@/lib/marketing-mailings-api";
import { marketingTemplateKeys, marketingTemplatesApi } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";
import { useMarketingMutation } from "../components/useMarketingMutation";
import { CheckList } from "../designer/MailPreview";
import { TestFields } from "./TestFields";

const EVERYONE = "everyone";

/// How long the mailing takes at the configured pace and daily maximum.
function sendDuration(recipients: number, ratePerMinute: number, maxPerDay: number): string {
  if (recipients > maxPerDay) return `about ${Math.ceil(recipients / maxPerDay)} days, at most ${formatNumber(maxPerDay)} per 24 hours`;
  const minutes = Math.ceil(recipients / Math.max(1, ratePerMinute));
  if (minutes < 60) return `about ${minutes} ${minutes === 1 ? "minute" : "minutes"}`;
  const hours = Math.round(minutes / 30) / 2;
  return `about ${hours} ${hours === 1 ? "hour" : "hours"}`;
}

/// A draft: template, audience, checks, send. Every choice is saved at once.
export function MailingDraft({ mailing }: { mailing: Mailing }) {
  const templates = useQuery({ queryKey: marketingTemplateKeys.list(), queryFn: marketingTemplatesApi.list }).data ?? [];
  const segments = useQuery({ queryKey: marketingKeys.segments(), queryFn: marketingApi.segments }).data ?? [];
  const check = useQuery({ queryKey: marketingMailingKeys.check(mailing.id), queryFn: () => marketingMailingsApi.check(mailing.id) });
  const save = useMarketingMutation((patch: Partial<MailingInput>) => marketingMailingsApi.update(mailing.id, { ...mailingInput(mailing), ...patch }), { failure: "Could not save this choice." });

  return (
    <div className="space-y-4">
      <div className="glass-panel space-y-4 p-4">
        <Field label="Template" hint={mailing.templateId
          ? <Link to="/marketing/templates/$templateId" params={{ templateId: mailing.templateId }} className="text-primary hover:underline">Open this template to change the mail</Link>
          : "Make one on the Templates tab first."}>
          <Select value={mailing.templateId ?? ""} disabled={save.isPending} onValueChange={(templateId) => save.mutate({ templateId })}>
            <SelectTrigger aria-label="Template"><SelectValue placeholder="Choose a template" /></SelectTrigger>
            <SelectContent>{templates.map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}</SelectContent>
          </Select>
        </Field>
        {mailing.audience === "Resend" ? (
          <Field label="Recipients" hint="Who got the first mailing, but did not click, answer or use a ticket button. Opens don't count, because they are too uncertain.">
            <p className="text-sm text-foreground">{mailing.audienceLabel}</p>
          </Field>
        ) : <Field label="Recipients">
          <Select value={mailing.audience === "Everyone" ? EVERYONE : mailing.segmentId ?? ""} disabled={save.isPending}
            onValueChange={(v) => save.mutate(v === EVERYONE ? { audience: "Everyone", segmentId: null } : { audience: "Segment", segmentId: v })}>
            <SelectTrigger aria-label="Recipients"><SelectValue placeholder="Choose a segment" /></SelectTrigger>
            <SelectContent>
              <SelectItem value={EVERYONE}>Everyone on the list</SelectItem>
              {segments.map((s) => <SelectItem key={s.id} value={s.id}>{s.name}</SelectItem>)}
            </SelectContent>
          </Select>
        </Field>}
        {check.data && (
          <fieldset className="space-y-1.5 text-sm">
            <legend className="mb-1.5 text-xs font-medium text-muted-foreground">Measure</legend>
            <label className="flex items-center gap-2 text-foreground">
              <input type="checkbox" checked={check.data.tracking.clicks} disabled={save.isPending || check.isFetching} onChange={(e) => save.mutate({ trackClicks: e.target.checked })} />
              Which links are clicked
            </label>
            <label className="flex items-center gap-2 text-foreground">
              <input type="checkbox" checked={check.data.tracking.opens} disabled={save.isPending || check.isFetching} onChange={(e) => save.mutate({ trackOpens: e.target.checked })} />
              Whether the mail is opened (an indication only)
            </label>
            <p className="text-[11px] text-muted-foreground">
              {check.data.tracking.clicks
                ? "Say in your privacy statement that you measure this."
                : "Without clicks you can't mail the people who did not react again."}
            </p>
          </fieldset>
        )}
        <TestFields mailing={mailing} templates={templates} disabled={save.isPending} onChange={(test) => save.mutate({ test })} />
      </div>
      {check.isError && <p className="text-sm text-destructive">{errorMessage(check.error, "Could not check this mailing.")}</p>}
      {check.data && <SendPanel mailing={mailing} check={check.data} busy={check.isFetching || save.isPending} onStale={() => void check.refetch()} />}
    </div>
  );
}

function SendPanel({ mailing, check, busy, onStale }: { mailing: Mailing; check: MailingCheck; busy: boolean; onStale: () => void }) {
  const zone = useServerTimeZone();
  const [later, setLater] = React.useState(false);
  const [at, setAt] = React.useState<string | null>(null);
  /// The number that was confirmed, so a changed number asks again.
  const [confirmed, setConfirmed] = React.useState<number | null>(null);
  const count = check.count;
  const recipients = count?.reachable ?? 0;
  const large = recipients > check.threshold;
  const send = useMarketingMutation(
    () => marketingMailingsApi.send(mailing.id, {
      templateVersion: check.templateVersion!, testTemplateVersion: check.testTemplateVersion, recipients, confirmed: large && confirmed === recipients, scheduledUtc: later ? at : null,
    }),
    { success: later ? "Mailing scheduled." : "Mailing started.", failure: "Could not start the mailing." },
  );
  const errors = check.checks.some((c) => c.severity === "error");
  const ready = !!count && !errors && recipients > 0 && (!later || !!at) && (!large || confirmed === recipients);
  const people = `${formatNumber(recipients)} ${recipients === 1 ? "person" : "people"}`;
  return (
    <div className="glass-panel space-y-4 p-4">
      {count && (
        <div className="space-y-1 text-sm">
          <p className="text-foreground"><span className="font-semibold">{people}</span> will get this mail. Sending takes {sendDuration(recipients, check.ratePerMinute, check.maxPerDay)}{mailing.testKind && mailing.testPercent < 100 && ", plus the wait for the winner"}.</p>
          {count.total > recipients && (
            <p className="text-xs text-muted-foreground">
              Left out: {formatNumber(count.optedOut)} unsubscribed, {formatNumber(count.blocked)} blocked.
            </p>
          )}
        </div>
      )}
      {check.checks.length > 0 && <CheckList checks={check.checks.map((c) => ({ ...c, blockId: null }))} onSelect={() => undefined} />}
      <fieldset className="flex flex-wrap items-center gap-4 text-sm">
        <legend className="mb-1.5 text-xs font-medium text-muted-foreground">When</legend>
        <label className="inline-flex items-center gap-1.5"><input type="radio" name="sd-mk-when" checked={!later} onChange={() => setLater(false)} /> Now</label>
        <label className="inline-flex items-center gap-1.5"><input type="radio" name="sd-mk-when" checked={later} onChange={() => setLater(true)} /> Later</label>
        {later && <div className="w-60"><PendingTillField value={at} onCommit={setAt} commitOnChange pastMessage="Choose a moment in the future." /></div>}
      </fieldset>
      {large && (
        <label className="flex items-start gap-2 rounded-md border border-destructive/30 bg-destructive/5 px-3 py-2 text-sm text-foreground">
          <input type="checkbox" className="mt-1" checked={confirmed === recipients} onChange={(e) => setConfirmed(e.target.checked ? recipients : null)} />
          <span>This is a large mailing. Yes, send it to {people}.</span>
        </label>
      )}
      <Button disabled={!ready || busy || send.isPending} onClick={() => send.mutate(undefined, { onError: onStale })}>
        {later ? <CalendarClock className="mr-1.5 h-4 w-4" /> : <Send className="mr-1.5 h-4 w-4" />}
        {later ? (at ? `Schedule for ${formatDateTime(at, zone)}` : "Schedule") : `Send to ${people}`}
      </Button>
      <p className="text-xs text-muted-foreground">
        The mail and the recipients are fixed when you send or schedule. Who unsubscribes before their mail goes out, is left out.
      </p>
    </div>
  );
}
