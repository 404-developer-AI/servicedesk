import { useQuery } from "@tanstack/react-query";
import { useAuth } from "@/auth/authStore";
import { timesheetCommentsApi } from "@/lib/timesheet-api";
import { backofficeFormKeys, backofficeFormsApi } from "@/lib/backoffice-forms-api";
import { campaignKeys, campaignsApi } from "@/lib/campaigns-api";
import { marketingMailingKeys, marketingMailingsApi } from "@/lib/marketing-mailings-api";

/// The nav entries that show a red dot. Each source is only fetched for the
/// users who can open the page, and kept fresh by its shell-level push.
export function useNavBadges(): string[] {
  const { user } = useAuth();

  // v0.0.84 — unread Timesheet → Comments (push invalidates ["timesheet"]).
  const hasTimesheet = !!user?.timesheetEnabled || !!user?.timesheetManager;
  const { data: tsCommentsUnread } = useQuery({
    queryKey: ["timesheet", "comments", "unread"],
    queryFn: timesheetCommentsApi.unreadCount,
    enabled: hasTimesheet,
    staleTime: 30_000,
  });

  // v0.1.54 — Back office forms; v0.1.61 only forms waiting for pickup count.
  const { data: boCounts } = useQuery({
    queryKey: backofficeFormKeys.counts(),
    queryFn: backofficeFormsApi.counts,
    enabled: !!user?.backofficeFormsEnabled,
    staleTime: 30_000,
    refetchOnWindowFocus: true,
  });

  // Campaigns — tickets waiting for a decision (an answer or an expired
  // timer). An answer-link answer and a decision push CampaignChanged; a mail
  // reply does not push, so the count also refreshes once a minute.
  const { data: campaignAttention } = useQuery({
    queryKey: campaignKeys.attention(),
    queryFn: campaignsApi.attention,
    enabled: !!user?.campaignsEnabled,
    staleTime: 30_000,
    refetchInterval: 60_000,
    refetchOnWindowFocus: true,
  });

  // Marketing — answers to review and mailings that were paused by themselves.
  const { data: marketingStatus } = useQuery({
    queryKey: marketingMailingKeys.status(),
    queryFn: marketingMailingsApi.status,
    enabled: !!user?.marketingEnabled,
    staleTime: 30_000,
    refetchInterval: 60_000,
    refetchOnWindowFocus: true,
  });
  const marketingWaiting = (marketingStatus?.review ?? 0) + (marketingStatus?.paused ?? 0);

  return [
    ...(hasTimesheet && (tsCommentsUnread?.count ?? 0) > 0 ? ["/timesheet"] : []),
    ...(user?.backofficeFormsEnabled && (boCounts?.ready ?? 0) > 0 ? ["/backoffice-forms"] : []),
    ...(user?.campaignsEnabled && (campaignAttention?.total ?? 0) > 0 ? ["/campaigns"] : []),
    ...(user?.marketingEnabled && marketingWaiting > 0 ? ["/marketing"] : []),
  ];
}
