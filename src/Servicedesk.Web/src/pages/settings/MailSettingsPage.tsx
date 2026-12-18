import { useQuery } from "@tanstack/react-query";
import { Mail } from "lucide-react";
import { settingsApi, type SettingEntry } from "@/lib/settings-api";
import { Badge } from "@/components/ui/badge";
import { Skeleton } from "@/components/ui/skeleton";
import { SettingField } from "@/components/settings/SettingField";
import { GraphSection } from "./GraphSection";
import { InboundMailboxesSection } from "./InboundMailboxesSection";
import { MarketingSettingsSection } from "./MarketingSettingsSection";
import { findEntry } from "@/components/settings/settingEntries";

const MAIL_QUERY_KEY = ["settings", "list", "Mail"] as const;
const STORAGE_QUERY_KEY = ["settings", "list", "Storage"] as const;
const JOBS_QUERY_KEY = ["settings", "list", "Jobs"] as const;

type Section = {
  title: string;
  description: string;
  keys: string[];
};

const SECTIONS: Section[] = [
  {
    title: "Polling & parsing",
    description: "How mailbox polling behaves and how mail bodies are normalized for search.",
    keys: [
      "Mail.PollingIntervalSeconds",
      "Mail.MaxBatchSize",
      "Mail.QuotedHistoryStripping",
    ],
  },
  {
    title: "Ingest behaviour",
    description: "What happens to a message after it has been converted to a ticket. Mark-as-read and move-to-folder need Microsoft Graph Mail.ReadWrite (application) permission.",
    keys: [
      "Mail.PlusAddressToken",
      "Mail.MarkAsReadOnIngest",
      "Mail.MoveOnIngest",
      "Mail.MoveSkippedOnIngest",
      "Mail.ProcessedFolderName",
      "Mail.AutoSubmittedAllowedSenders",
    ],
  },
  {
    title: "Reply threading",
    description:
      "Mail on an existing ticket goes out as a real reply to the customer's latest mail, so In-Reply-To / References headers are set. Ticket systems on the customer side (Kayako, Freshdesk, Zendesk, …) rely on these to add our reply to their existing ticket. Forwards are never threaded. Falls back to a plain new message when the customer's mail is no longer in the sending mailbox.",
    keys: ["Mail.ReplyThreadingEnabled"],
  },
  {
    title: "Forgotten-attachment warning",
    description:
      "Warn the agent before sending if their own typed message mentions an attachment but none is attached. Only the text the agent typed is scanned — never the quoted original — so replying to a customer who wrote 'attachment' never triggers it. Keywords are case- and accent-insensitive, comma-separated, and matched as substrings (EN + NL).",
    keys: [
      "Mail.ForgottenAttachmentEnabled",
      "Mail.ForgottenAttachmentKeywords",
    ],
  },
  {
    title: "Attachment limits",
    description: "Hard ceilings on uploaded files, incoming mail attachments and signature images.",
    keys: [
      "Storage.MaxAttachmentBytes",
      "Storage.MaxInboundAttachmentBytes",
      "Storage.InlineImageMaxBytes",
    ],
  },
  {
    title: "Retention",
    description: "How long raw .eml copies and completed job records are kept.",
    keys: [
      "Storage.RawEmlRetentionDays",
      "Jobs.CompletedRetentionDays",
      "Jobs.DeadLetterAckedRetentionDays",
    ],
  },
  {
    title: "Attachment worker",
    description: "How the background worker downloads Graph attachments. Defaults are safe; tune if you see backlog or Graph throttling.",
    keys: [
      "Jobs.AttachmentWorkerConcurrency",
      "Jobs.AttachmentWorkerPollSeconds",
      "Jobs.AttachmentMaxAttempts",
      "Jobs.AttachmentRetryBaseSeconds",
    ],
  },
  {
    title: "Disk monitoring",
    description: "Thresholds that raise disk-usage alerts and pause mail polling when storage is nearly full. Current usage is shown on the Health page (Blob storage).",
    keys: [
      "Storage.BlobRoot",
      "Storage.BlobDiskWarnPercent",
      "Storage.BlobDiskCriticalPercent",
    ],
  },
  {
    title: "Blob cleanup",
    description: "Stored files that nothing references anymore (deleted drafts, expired .eml copies, replaced photos) are removed after a grace period. Start in dry-run mode and check the figures on the Health page before letting it delete.",
    keys: [
      "Storage.BlobGcDryRun",
      "Storage.OrphanRetentionHours",
      "Storage.BlobGcIntervalHours",
    ],
  },
];

const QUERY_KEYS: Record<string, readonly unknown[]> = {
  Mail: MAIL_QUERY_KEY,
  Storage: STORAGE_QUERY_KEY,
  Jobs: JOBS_QUERY_KEY,
};

export function MailSettingsPage() {
  const mail = useQuery({
    queryKey: MAIL_QUERY_KEY,
    queryFn: () => settingsApi.list("Mail"),
  });
  const storage = useQuery({
    queryKey: STORAGE_QUERY_KEY,
    queryFn: () => settingsApi.list("Storage"),
  });
  const jobs = useQuery({
    queryKey: JOBS_QUERY_KEY,
    queryFn: () => settingsApi.list("Jobs"),
  });

  const loading = mail.isLoading || storage.isLoading || jobs.isLoading;
  const byCategory: Record<string, SettingEntry[] | undefined> = {
    Mail: mail.data,
    Storage: storage.data,
    Jobs: jobs.data,
  };

  return (
    <div className="flex flex-col gap-6">
      <header className="flex items-start justify-between gap-4">
        <div className="space-y-2">
          <div className="mb-2 text-primary">
            <Mail className="h-6 w-6" />
          </div>
          <h1 className="text-display-md font-semibold text-foreground">Mail</h1>
          <p className="max-w-xl text-sm text-muted-foreground">
            Mailbox polling cadence, attachment limits and retention windows. Runtime behavior
            lands with v0.0.8 step 4 — for now these are the knobs the future pipeline will read.
          </p>
        </div>
        <Badge className="border border-glass bg-glass text-xs font-normal text-muted-foreground">
          Admin only
        </Badge>
      </header>

      {loading ? (
        <div className="flex flex-col gap-3">
          <Skeleton className="h-24 w-full" />
          <Skeleton className="h-24 w-full" />
        </div>
      ) : (
        <>
        <GraphSection />
        <InboundMailboxesSection />
        <MarketingSettingsSection />
        {SECTIONS.map((section) => (
          <section
            key={section.title}
            className="rounded-lg border border-glass-strong bg-glass p-5"
          >
            <header className="mb-4 space-y-1">
              <h2 className="text-xs font-medium uppercase tracking-widest text-muted-foreground/60">
                {section.title}
              </h2>
              <p className="text-xs text-muted-foreground">{section.description}</p>
            </header>
            <div>
              {section.keys.map((key) => {
                const category = key.split(".")[0]!;
                const entry = findEntry(byCategory[category], key);
                if (!entry) return null;
                return (
                  <SettingField
                    key={key}
                    entry={entry}
                    queryKey={QUERY_KEYS[category]!}
                  />
                );
              })}
            </div>
          </section>
        ))}
        </>
      )}
    </div>
  );
}
