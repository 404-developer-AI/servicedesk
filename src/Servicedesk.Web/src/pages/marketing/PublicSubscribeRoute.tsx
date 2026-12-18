import { useParams } from "@tanstack/react-router";
import { PublicSubscribeConfirmPage, PublicSubscribePage } from "./PublicSubscribePage";

/// Lazy route component for `/subscribe/$formId` (bare shell, no session).
export function PublicSubscribeRoute() {
  const { formId } = useParams({ from: "/subscribe/$formId" });
  return <PublicSubscribePage formId={formId} />;
}

/// `/subscribe/confirm/$token`: the link in the confirmation mail.
export function PublicSubscribeConfirmRoute() {
  const { token } = useParams({ from: "/subscribe/confirm/$token" });
  return <PublicSubscribeConfirmPage token={token} />;
}
