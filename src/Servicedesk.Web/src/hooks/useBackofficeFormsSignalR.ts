import * as React from "react";
import { HubConnectionState } from "@microsoft/signalr";
import { useQueryClient } from "@tanstack/react-query";
import { ensureNotificationConnection } from "@/hooks/useNotificationSignalR";
import { getConnection } from "@/hooks/usePresence";
import { BACKOFFICE_FORMS_KEY, backofficeFormKeys } from "@/lib/backoffice-forms-api";

/// v0.1.54 — `BackofficeFormsChanged` (payload-less) on the shared per-user
/// notifications hub: the server only sends it to Back office forms users.
/// Invalidates the work list, the counts (red nav dot) and open detail
/// dialogs. v0.1.61 — `BackofficePresenceChanged`: a back-office user opened
/// or left a ticket; only the presence query refetches (debounced, since
/// every ticket switch of every back-office user pings). Mounted once at
/// shell level, only for flag holders.
export function useBackofficeFormsSignalR(enabled: boolean) {
  const queryClient = useQueryClient();

  React.useEffect(() => {
    if (!enabled) return;
    const hub = ensureNotificationConnection();
    const handle = () => {
      void queryClient.invalidateQueries({ queryKey: BACKOFFICE_FORMS_KEY });
    };
    let timer: ReturnType<typeof setTimeout> | null = null;
    const presence = () => {
      if (timer) clearTimeout(timer);
      timer = setTimeout(() => {
        void queryClient.invalidateQueries({ queryKey: backofficeFormKeys.presence() });
      }, 400);
    };
    hub.on("BackofficeFormsChanged", handle);
    hub.on("BackofficePresenceChanged", presence);
    if (hub.state === HubConnectionState.Disconnected) {
      hub.start().catch(() => {});
    }
    return () => {
      if (timer) clearTimeout(timer);
      hub.off("BackofficeFormsChanged", handle);
      hub.off("BackofficePresenceChanged", presence);
    };
  }, [enabled, queryClient]);
}

/// The list shows ticket data (status → "Waiting for customer" vs pickup,
/// subject, company) that changes without any form changing: an agent sets
/// the ticket to Pending in the overlay, or a colleague edits it. Every
/// session gets `TicketListUpdated(ticketId)` on the presence hub; when it
/// names a ticket in the loaded rows, the list and the counts (tab badge +
/// red nav dot) refetch. Debounced — a save can ping several times.
/// Mounted by the Back office forms page only.
export function useBackofficeListTicketRefresh(ticketIds: readonly string[]) {
  const queryClient = useQueryClient();
  const idsRef = React.useRef<ReadonlySet<string>>(new Set());
  React.useEffect(() => {
    idsRef.current = new Set(ticketIds);
  }, [ticketIds]);

  React.useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | null = null;
    const onListUpdated = (ticketId: string) => {
      if (!idsRef.current.has(ticketId)) return;
      if (timer) clearTimeout(timer);
      timer = setTimeout(() => {
        timer = null;
        void queryClient.invalidateQueries({ queryKey: BACKOFFICE_FORMS_KEY });
      }, 500);
    };
    const hub = getConnection();
    hub.on("TicketListUpdated", onListUpdated);
    return () => {
      hub.off("TicketListUpdated", onListUpdated);
      if (timer) clearTimeout(timer);
    };
  }, [queryClient]);
}
