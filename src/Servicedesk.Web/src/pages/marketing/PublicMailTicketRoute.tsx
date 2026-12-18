import { useParams } from "@tanstack/react-router";
import { PublicMailTicketPage } from "./PublicMailTicketPage";

/// Lazy route component for `/mail-ticket/$token/$blockId` (bare shell, no session).
export function PublicMailTicketRoute() {
  const { token, blockId } = useParams({ from: "/mail-ticket/$token/$blockId" });
  return <PublicMailTicketPage token={token} blockId={blockId} />;
}
