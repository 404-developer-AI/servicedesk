import { useParams } from "@tanstack/react-router";
import { PublicMailPreferencesPage } from "./PublicMailPreferencesPage";

/// Lazy route component for `/mail-preferences/$token` (bare shell, no session).
export function PublicMailPreferencesRoute() {
  const { token } = useParams({ from: "/mail-preferences/$token" });
  return <PublicMailPreferencesPage token={token} />;
}
