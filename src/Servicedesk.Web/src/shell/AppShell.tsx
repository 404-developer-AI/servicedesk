import * as React from "react";
import { Outlet, useRouter } from "@tanstack/react-router";
import { Toaster } from "sonner";
import { useQuery } from "@tanstack/react-query";
import { Sidebar } from "@/shell/Sidebar";
import { CriticalBanner } from "@/components/health/CriticalBanner";
import { MaintenanceBanner } from "@/components/maintenance/MaintenanceBanner";
import { IncomingCallPopup } from "@/components/integrations/IncomingCallPopup";
import { KbChatWidget } from "@/components/integrations/KbChatWidget";
import { useSecondarySidebarStore } from "@/stores/useSecondarySidebarStore";
import { usePresenceConnection } from "@/hooks/usePresence";
import { useNotificationSignalR } from "@/hooks/useNotificationSignalR";
import { useTimesheetCommentsSignalR } from "@/hooks/useTimesheetCommentsSignalR";
import { useBackofficeFormsSignalR } from "@/hooks/useBackofficeFormsSignalR";
import { useCampaignsSignalR } from "@/hooks/useCampaignsSignalR";
import { useGroupTagsSignalR } from "@/hooks/useGroupTagsSignalR";
import { useIntegrationsSignalR } from "@/hooks/useIntegrationsSignalR";
import { useTelavoxCallStream } from "@/hooks/useTelavoxCallStream";
import { useWorkspaceAutoSave } from "@/hooks/useWorkspaceAutoSave";
import { useUpdateCheck } from "@/hooks/useUpdateCheck";
import { settingsApi } from "@/lib/settings-api";
import { useAuth } from "@/auth/authStore";
import { useTheme } from "@/app/ThemeProvider";
import { OrderPillHost } from "@/pages/orders/OrderPillHost";
import { MinimizedFormsTray } from "@/components/forms/MinimizedFormsTray";
import { TicketOverlayHost } from "@/components/ticket-overlay/TicketOverlayHost";
import { startRum } from "@/lib/rum";

export function AppShell() {
  usePresenceConnection();
  // Hoisted to shell-level so the IntegrationsHub handlers stay registered
  // for the entire authenticated session — page-level callers would tear
  // down their handlers on navigation, leaving the singleton connection
  // open with zero handlers and producing "no client method found"
  // warnings every time the server pushed a sync-tick or status flip.
  useIntegrationsSignalR();
  // v0.0.34 — Telavox call-popup stream. Internally role-gates so the
  // WebSocket only opens for Agent/Admin sessions; the hub itself enforces
  // the same policy server-side.
  useTelavoxCallStream();
  useWorkspaceAutoSave();
  // v0.0.96 — detect a deployed update (SignalR reconnect / tab focus) and
  // reload or show the "new version" toast per App.UpdateRefresh.Mode.
  useUpdateCheck();

  // Pull the popup-duration from settings so the toast-duration is admin-
  // tunable without a client rebuild. Falls back to 10s while the query
  // is in flight. Cached aggressively — the setting rarely changes.
  const notificationSettings = useQuery({
    queryKey: ["settings", "notifications"],
    queryFn: () => settingsApi.notifications(),
    staleTime: 5 * 60_000,
  });
  const popupDurationMs = (notificationSettings.data?.popupDurationSeconds ?? 10) * 1000;
  useNotificationSignalR(popupDurationMs);
  // v0.1.54 — group tags (toast + shared block refresh).
  useGroupTagsSignalR(popupDurationMs);
  // v0.0.84 — Timesheet → Comments per-user push (red dots + inbox refresh).
  useTimesheetCommentsSignalR();

  const secondarySidebar = useSecondarySidebarStore((s) => s.content);
  const { user } = useAuth();
  // v0.1.54 — Back office forms work-list / red-dot refresh (flag holders only).
  useBackofficeFormsSignalR(!!user?.backofficeFormsEnabled);
  // Campaigns pages + the red nav dot (flag holders only).
  useCampaignsSignalR(!!user?.campaignsEnabled);

  // v0.1.24 — real-user performance monitoring for staff sessions. The
  // module asks the server whether (and how often) to report, so it is a
  // no-op while the Frontend collector is off. Started once per page load.
  const router = useRouter();
  const isStaff = user?.role === "Agent" || user?.role === "Admin";
  React.useEffect(() => {
    if (isStaff) void startRum(router);
  }, [isStaff, router]);
  // Sonner palette: Nebula keeps its dark toasts in both modes (they sit on
  // the glass canvas either way); Steaan's flat light surfaces get light
  // toasts so the stack doesn't read as a foreign dark block.
  const { family } = useTheme();
  const toasterTheme = family === "steaan" ? "light" : "dark";

  return (
    <div className="app-background relative flex h-screen overflow-hidden" data-testid="app-shell">
      <Sidebar />
      {secondarySidebar}
      <div className="relative flex min-w-0 flex-1 flex-col">
        {/* Blurs the content (never the sidebar) while a sidebar tag
            preview is open — pure CSS on html[data-tag-preview-open]. */}
        <div className="sd-tag-preview-scrim" aria-hidden />
        <MaintenanceBanner variant="shell" />
        <CriticalBanner />
        <main className="flex-1 min-h-0 px-6 pt-6 pb-3 overflow-y-auto flex flex-col">
          <Outlet />
        </main>
      </div>
      <Toaster theme={toasterTheme} position="bottom-right" />
      <IncomingCallPopup />
      <KbChatWidget />
      <MinimizedFormsTray />
      <TicketOverlayHost />
      {user?.adsolutOrdersEnabled && <OrderPillHost />}
    </div>
  );
}
