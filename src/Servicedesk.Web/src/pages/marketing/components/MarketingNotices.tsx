import * as React from "react";
import { Clock, TriangleAlert } from "lucide-react";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { cn } from "@/lib/utils";
import { useMarketingStatus } from "./useMarketingStatus";

export function Notice({ tone = "info", children }: { tone?: "info" | "danger"; children: React.ReactNode }) {
  const Icon = tone === "danger" ? TriangleAlert : Clock;
  return (
    <div role={tone === "danger" ? "alert" : "status"} className={cn(
      "flex items-start gap-2 rounded-md border px-3 py-2 text-sm text-foreground",
      tone === "danger" ? "border-destructive/30 bg-destructive/5" : "border-glass-strong bg-glass",
    )}>
      <Icon className={cn("mt-0.5 h-4 w-4 shrink-0", tone === "danger" ? "text-destructive" : "text-muted-foreground")} />
      <div className="min-w-0">{children}</div>
    </div>
  );
}

/// Why mail is not going out, or answers are not coming in, for all mailings.
export function MarketingNotices() {
  const zone = useServerTimeZone();
  const status = useMarketingStatus();
  if (!status) return null;
  return (
    <>
      {status.holdUntilUtc && (
        <Notice>Sending waits until {formatDateTime(status.holdUntilUtc, zone)} and then continues by itself. {status.holdReason}</Notice>
      )}
      {status.dailyLimitUntilUtc && (
        <Notice>The maximum per 24 hours is reached. The rest goes out from {formatDateTime(status.dailyLimitUntilUtc, zone)}.</Notice>
      )}
      {status.inboxError && (
        <Notice tone="danger">Answers and undeliverable mail can't be read from the marketing mailbox: {status.inboxError}</Notice>
      )}
    </>
  );
}
