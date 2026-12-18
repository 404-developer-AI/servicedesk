import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { Mails } from "lucide-react";
import { toast } from "sonner";
import { CollapsibleSettingsCard } from "@/components/settings/CollapsibleSettingsCard";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { errorMessage } from "@/lib/http";
import { marketingApi } from "@/lib/marketing-api";
import { MarketingLogoSetting } from "./MarketingLogoSetting";

const KEYS: ReadonlyArray<{ key: string; label: string; rows?: number; queue?: string; color?: boolean }> = [
  { key: "Marketing.FromMailbox", label: "Marketing mailbox" },
  { key: "Marketing.SenderName", label: "Sender name" },
  { key: "Marketing.FooterText", label: "Company details in the footer", rows: 3 },
  { key: "Marketing.BrandAccentColor", label: "Company colour: accent", color: true },
  { key: "Marketing.BrandDarkColor", label: "Company colour: dark areas", color: true },
  { key: "Marketing.BrandTextColor", label: "Company colour: text", color: true },
  { key: "Marketing.BrandBackgroundColor", label: "Company colour: around the mail", color: true },
  { key: "Marketing.BrandLogoOnDark", label: "Logo is made for a dark background" },
  { key: "Marketing.UnsubscribeLinkText", label: "Unsubscribe link text" },
  { key: "Marketing.ServiceFooterText", label: "Line under service mail" },
  { key: "Marketing.ProcessReplies", label: "Read the marketing mailbox" },
  { key: "Marketing.ReplyQueueId", label: "Queue for answers", queue: "Not set (answers wait for review)" },
  { key: "Marketing.AutoReplyKeywords", label: "Words of an automatic reply", rows: 3 },
  { key: "Marketing.TrackOpens", label: "Measure opens" },
  { key: "Marketing.TrackClicks", label: "Measure clicks" },
  { key: "Marketing.ScannerSeconds", label: "Ignore scanners (seconds)" },
  { key: "Marketing.SendRatePerMinute", label: "Mails per minute" },
  { key: "Marketing.MaxPerDay", label: "Maximum per 24 hours" },
  { key: "Marketing.ConfirmThreshold", label: "Extra confirmation above" },
  { key: "Marketing.MaxScheduleDays", label: "Schedule at most (days ahead)" },
  { key: "Marketing.BounceStopPercent", label: "Pause at undeliverable (%)" },
  { key: "Marketing.BounceStopMinimum", label: "Pause from undeliverable mails" },
  { key: "Marketing.SignupLinkDays", label: "Sign-up link works (days)" },
  { key: "Marketing.SignupMaxPerHour", label: "Sign-ups per hour" },
  { key: "Marketing.MaxImagesKb", label: "Images per mail (KB)" },
  { key: "Marketing.AiModel", label: "AI model" },
  { key: "Marketing.AiEffort", label: "AI effort" },
  { key: "Marketing.AiHouseStyle", label: "AI house style", rows: 4 },
  { key: "Marketing.ImportMaxRows", label: "Rows per import" },
  { key: "Marketing.ImportMaxFileMb", label: "Import file size (MB)" },
];

/// Marketing under Settings → Mail: the separate mailbox, company look, AI writing
/// help, import limits and a real test mail. Who may use Marketing is the per-user flag (Settings → Users).
export function MarketingSettingsSection() {
  const [email, setEmail] = React.useState("");
  const send = useMutation({
    mutationFn: () => marketingApi.sendTestMail(email.trim()),
    onSuccess: () => toast.success("Test mail sent. Check that your mail program shows an unsubscribe button."),
    onError: (err) => toast.error(errorMessage(err, "Could not send the test mail.")),
  });
  return (
    <div className="space-y-2">
      <CollapsibleSettingsCard
        category="Marketing"
        icon={<Mails className="h-5 w-5" />}
        title="Marketing"
        description="The mailbox, company colours and footer of marketing mail, sending pace, answers, measuring opens and clicks, sign-up forms, AI writing help and the import limits. Who may use Marketing is the per-user Marketing flag under Settings → Users."
        keys={KEYS}
      />
      <MarketingLogoSetting />
      <form className="flex flex-wrap items-center gap-2 px-5" onSubmit={(e) => { e.preventDefault(); if (email.trim()) send.mutate(); }}>
        <Input type="email" value={email} maxLength={254} onChange={(e) => setEmail(e.target.value)} placeholder="Your own address"
          aria-label="Address for the marketing test mail" className="w-64" />
        <Button type="submit" variant="outline" disabled={!email.trim() || send.isPending}>Send marketing test mail</Button>
        <span className="text-xs text-muted-foreground">Checks the mailbox and the unsubscribe button with one real mail.</span>
      </form>
    </div>
  );
}
