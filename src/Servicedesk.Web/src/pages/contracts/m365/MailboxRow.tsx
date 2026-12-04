import { formatDateTimeMedium } from "@/lib/dateFormat";
import type { M365Mailbox } from "@/lib/contract-m365-api";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { cn } from "@/lib/utils";

/// One mailbox row of the Microsoft 365 matching table, with its
/// "Exclude from report" tick and the spam-filter / backup verdict pills.
export function MailboxRow({
  mailbox,
  showSpamFilter,
  showVeeam,
  onExcludedChange,
}: {
  mailbox: M365Mailbox;
  showSpamFilter: boolean;
  showVeeam: boolean;
  onExcludedChange: (excluded: boolean) => void;
}) {
  const label = mailbox.displayName || mailbox.upn || mailbox.mail || "mailbox";
  return (
    <tr
      className={cn(
        "border-b border-glass align-top transition-colors hover:bg-glass-hover",
        mailbox.excluded && "[&>td:not(:first-child)]:opacity-45",
      )}
    >
      <td className="px-3 py-2.5 text-center">
        <input
          type="checkbox"
          checked={mailbox.excluded}
          onChange={(e) => onExcludedChange(e.target.checked)}
          aria-label={`Exclude ${label} from the report`}
          className="h-3.5 w-3.5 cursor-pointer rounded border border-glass-strong bg-glass accent-primary"
        />
      </td>
      <td className="px-3 py-2.5">
        <span className="inline-flex rounded-full border border-glass bg-glass px-2 py-0.5 text-[11px] capitalize text-muted-foreground">
          {mailbox.mailboxType ?? "—"}
        </span>
      </td>
      <td className="px-3 py-2.5 text-foreground">
        {mailbox.displayName || "—"}
        {mailbox.excluded && (
          <span className="ml-2 rounded-full border border-glass bg-glass px-1.5 py-0.5 text-[10px] uppercase tracking-wider text-muted-foreground">
            Excluded
          </span>
        )}
      </td>
      <td className="px-3 py-2.5 font-mono text-xs text-muted-foreground">{mailbox.upn || mailbox.mail || "—"}</td>
      <td className="px-3 py-2.5">
        {mailbox.enabled === null ? (
          <span className="text-muted-foreground">—</span>
        ) : mailbox.enabled ? (
          <span className="text-emerald-300">Yes</span>
        ) : (
          <span className="text-rose-300">No</span>
        )}
      </td>
      {showSpamFilter && (
        <td className="px-3 py-2.5">
          <SpamFilterBadge protected_={mailbox.spamFilterProtected} />
        </td>
      )}
      {showVeeam && (
        <>
          <td className="px-3 py-2.5">
            <BackupBadge
              protected_={mailbox.onedriveProtected}
              restorePoints={mailbox.onedriveRestorePoints}
              lastBackupUtc={mailbox.onedriveLastBackupUtc}
            />
          </td>
          <td className="px-3 py-2.5">
            <BackupBadge
              protected_={mailbox.exchangeProtected}
              restorePoints={mailbox.exchangeRestorePoints}
              lastBackupUtc={mailbox.exchangeLastBackupUtc}
            />
          </td>
        </>
      )}
      <td className="px-3 py-2.5 text-xs text-muted-foreground">{mailbox.licenses || "—"}</td>
    </tr>
  );
}

/// Veeam backup verdict for one mailbox+service. Protected = VSPC has a backup
/// object for this display name in that repository; hovering the pill reveals
/// the last-backup time and how many restore points we hold. Unprotected = the
/// company is in VSPC but this mailbox has no backup object for the service.
function BackupBadge({
  protected_,
  restorePoints,
  lastBackupUtc,
}: {
  protected_: boolean | null;
  restorePoints: number | null;
  lastBackupUtc: string | null;
}) {
  if (protected_ === null) return <span className="text-muted-foreground">—</span>;
  if (!protected_) {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full border border-glass-strong bg-glass-strong px-2 py-0.5 text-[11px] text-muted-foreground">
        <span className="h-1.5 w-1.5 rounded-full bg-muted-foreground/50" /> Unprotected
      </span>
    );
  }
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <span className="inline-flex cursor-default items-center gap-1.5 rounded-full border border-emerald-400/30 bg-emerald-500/10 px-2 py-0.5 text-[11px] text-emerald-300">
          <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" /> Protected
        </span>
      </TooltipTrigger>
      <TooltipContent className="border border-glass-strong bg-popover text-popover-foreground">
        <div className="space-y-0.5">
          <div className="text-[11px] text-muted-foreground">
            Last backup:{" "}
            <span className="text-foreground">{formatBackupStamp(lastBackupUtc)}</span>
          </div>
          <div className="text-[11px] text-muted-foreground">
            Restore points:{" "}
            <span className="tabular-nums text-foreground">{restorePoints ?? 0}</span>
          </div>
        </div>
      </TooltipContent>
    </Tooltip>
  );
}

/// Absolute, server-sourced backup timestamp for the Protected pill hover.
function formatBackupStamp(iso: string | null): string {
  if (!iso) return "unknown";
  return formatDateTimeMedium(iso);
}

/// Sophos spam-filter verdict for one mailbox. Protected = its address is in
/// the matched Sophos tenant's mailbox set; Unprotected = it is not.
function SpamFilterBadge({ protected_ }: { protected_: boolean | null }) {
  if (protected_ === null) return <span className="text-muted-foreground">—</span>;
  return protected_ ? (
    <span className="inline-flex items-center gap-1.5 rounded-full border border-emerald-400/30 bg-emerald-500/10 px-2 py-0.5 text-[11px] text-emerald-300">
      <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" /> Protected
    </span>
  ) : (
    <span className="inline-flex items-center gap-1.5 rounded-full border border-glass-strong bg-glass-strong px-2 py-0.5 text-[11px] text-muted-foreground">
      <span className="h-1.5 w-1.5 rounded-full bg-muted-foreground/50" /> Unprotected
    </span>
  );
}

/// Header summary chip: a labelled count (e.g. "Spam filter 9/15"). The tone is
/// brand-coded rather than coverage-coded — Sophos blue for the spam filter,
/// Veeam green for backup licences, neutral grey for everything else.
