import {
  createRootRoute,
  createRoute,
  createRouter,
  lazyRouteComponent,
  redirect,
  Outlet,
  useRouterState,
} from "@tanstack/react-router";
import { AppShell } from "@/shell/AppShell";
import { StubPage } from "@/shell/StubPage";
import type { Role } from "@/lib/roles";
import { authStore } from "@/auth/authStore";
import { portalAuthStore } from "@/auth/portalAuth";
import { DashboardPage } from "@/pages/dashboard/DashboardPage";
import { PublicIntakeFormPage } from "@/pages/intake/PublicIntakeFormPage";
import { PublicSurveyPage } from "@/pages/surveys/PublicSurveyPage";
import { PublicKbArticlePage } from "@/pages/kb/PublicKbArticlePage";
import { SettingsLayout } from "@/shell/SettingsLayout";
import { LoginPage } from "@/pages/auth/LoginPage";
import { PortalLoginPage } from "@/portal/pages/PortalLoginPage";
import { PortalRegisterPage } from "@/portal/pages/PortalRegisterPage";
import {
  PortalForgotPasswordPage,
  PortalInvitationPage,
  PortalResetPasswordPage,
  PortalVerifyEmailPage,
} from "@/portal/pages/PortalTokenPages";
import { PortalShell } from "@/portal/PortalShell";
import { PortalTicketsPage } from "@/portal/pages/PortalTicketsPage";
import { PortalTicketDetailPage } from "@/portal/pages/PortalTicketDetailPage";
import { PortalNewTicketPage } from "@/portal/pages/PortalNewTicketPage";
import { PortalAccountPage } from "@/portal/pages/PortalAccountPage";
import { SetupWizardPage } from "@/pages/auth/SetupWizardPage";
import { TicketListPage } from "@/pages/tickets/TicketListPage";
import { TicketDetailPage } from "@/pages/tickets/TicketDetailPage";
import { isMobilePath, mobilePathFor, shouldUseMobile } from "@/mobile/mobileMode";

// Route pages are code-split; hot paths (dashboard, ticket list/detail, auth, portal, public forms) stay eager.
const AuditLogPage = lazyRouteComponent(() => import("@/pages/settings/AuditLogPage"), "AuditLogPage");
const IpBlockingPage = lazyRouteComponent(() => import("@/pages/settings/IpBlockingPage"), "IpBlockingPage");
const GeneralSettingsPage = lazyRouteComponent(() => import("@/pages/settings/GeneralSettingsPage"), "GeneralSettingsPage");
const HealthSettingsPage = lazyRouteComponent(() => import("@/pages/settings/HealthSettingsPage"), "HealthSettingsPage");
const IntegrationsSettingsPage = lazyRouteComponent(() => import("@/pages/settings/IntegrationsSettingsPage"), "IntegrationsSettingsPage");
const AdsolutIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/AdsolutIntegrationPage"), "AdsolutIntegrationPage");
const AdsolutCoveragePage = lazyRouteComponent(() => import("@/pages/settings/AdsolutCoveragePage"), "AdsolutCoveragePage");
const TelavoxIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/TelavoxIntegrationPage"), "TelavoxIntegrationPage");
const ClaudeIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/ClaudeIntegrationPage"), "ClaudeIntegrationPage");
const ZammadIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/ZammadIntegrationPage"), "ZammadIntegrationPage");
const TrmmIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/TrmmIntegrationPage"), "TrmmIntegrationPage");
const M365IntegrationPage = lazyRouteComponent(() => import("@/pages/settings/M365IntegrationPage"), "M365IntegrationPage");
const SophosIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/SophosIntegrationPage"), "SophosIntegrationPage");
const VeeamIntegrationPage = lazyRouteComponent(() => import("@/pages/settings/VeeamIntegrationPage"), "VeeamIntegrationPage");
const AssetsPage = lazyRouteComponent(() => import("@/pages/assets/AssetsPage"), "AssetsPage");
const OrdersPage = lazyRouteComponent(() => import("@/pages/orders/OrdersPage"), "OrdersPage");
const StatisticsPage = lazyRouteComponent(() => import("@/pages/statistics/StatisticsPage"), "StatisticsPage");
const ContractsPage = lazyRouteComponent(() => import("@/pages/contracts/ContractsPage"), "ContractsPage");
const ContractArticlesPage = lazyRouteComponent(() => import("@/pages/contracts/ContractArticlesPage"), "ContractArticlesPage");
const ContractsOverviewPage = lazyRouteComponent(() => import("@/pages/contracts/ContractsOverviewPage"), "ContractsOverviewPage");
const ContractM365Page = lazyRouteComponent(() => import("@/pages/contracts/ContractM365Page"), "ContractM365Page");
const ContractM365CompanyPage = lazyRouteComponent(() => import("@/pages/contracts/ContractM365CompanyPage"), "ContractM365CompanyPage");
const ContractsSettingsPage = lazyRouteComponent(() => import("@/pages/contracts/ContractsSettingsPage"), "ContractsSettingsPage");
const ZammadImportRunsListPage = lazyRouteComponent(() => import("@/pages/settings/zammad/ZammadImportRunsListPage"), "ZammadImportRunsListPage");
const ZammadImportRunDetailPage = lazyRouteComponent(() => import("@/pages/settings/zammad/ZammadImportRunDetailPage"), "ZammadImportRunDetailPage");
const MailSettingsPage = lazyRouteComponent(() => import("@/pages/settings/MailSettingsPage"), "MailSettingsPage");
const MailDiagnosticsPage = lazyRouteComponent(() => import("@/pages/settings/MailDiagnosticsPage"), "MailDiagnosticsPage");
const SlaSettingsPage = lazyRouteComponent(() => import("@/pages/settings/SlaSettingsPage"), "SlaSettingsPage");
const IntakeFormsSettingsPage = lazyRouteComponent(() => import("@/pages/settings/IntakeFormsSettingsPage"), "IntakeFormsSettingsPage");
const TemplatesSettingsPage = lazyRouteComponent(() => import("@/pages/settings/TemplatesSettingsPage"), "TemplatesSettingsPage");
const SurveysSettingsPage = lazyRouteComponent(() => import("@/pages/settings/SurveysSettingsPage"), "SurveysSettingsPage");
const SurveyEditorPage = lazyRouteComponent(() => import("@/pages/settings/surveys/SurveyEditorPage"), "SurveyEditorPage");
const SurveyResultsPage = lazyRouteComponent(() => import("@/pages/settings/surveys/SurveyResultsPage"), "SurveyResultsPage");
const TicketsSettingsPage = lazyRouteComponent(() => import("@/pages/settings/TicketsSettingsPage"), "TicketsSettingsPage");
const TriggersSettingsPage = lazyRouteComponent(() => import("@/pages/settings/TriggersSettingsPage"), "TriggersSettingsPage");
const TriggerRunsPage = lazyRouteComponent(() => import("@/pages/settings/triggers/TriggerRunsPage"), "TriggerRunsPage");
const PortalSettingsPage = lazyRouteComponent(() => import("@/pages/settings/PortalSettingsPage"), "PortalSettingsPage");
const ProfilePage = lazyRouteComponent(() => import("@/pages/profile/ProfilePage"), "ProfilePage");
const MentionHistoryPage = lazyRouteComponent(() => import("@/pages/profile/MentionHistoryPage"), "MentionHistoryPage");
const ViewsSettingsPage = lazyRouteComponent(() => import("@/pages/settings/ViewsSettingsPage"), "ViewsSettingsPage");
const QueueAccessSettingsPage = lazyRouteComponent(() => import("@/pages/settings/QueueAccessSettingsPage"), "QueueAccessSettingsPage");
const UsersSettingsPage = lazyRouteComponent(() => import("@/pages/settings/UsersSettingsPage"), "UsersSettingsPage");
const ViewGroupsSettingsPage = lazyRouteComponent(() => import("@/pages/settings/ViewGroupsSettingsPage"), "ViewGroupsSettingsPage");
const CompaniesSettingsPage = lazyRouteComponent(() => import("@/pages/settings/CompaniesSettingsPage"), "CompaniesSettingsPage");
const CompanyDetailPage = lazyRouteComponent(() => import("@/pages/companies/CompanyDetailPage"), "CompanyDetailPage");
const ContactsPage = lazyRouteComponent(() => import("@/pages/contacts/ContactsPage"), "ContactsPage");
const ContactDetailPage = lazyRouteComponent(() => import("@/pages/contacts/ContactDetailPage"), "ContactDetailPage");
const TicketComposePage = lazyRouteComponent(() => import("@/pages/tickets/TicketComposePage"), "TicketComposePage");
const TicketChecklistPopoutPage = lazyRouteComponent(() => import("@/pages/tickets/TicketChecklistPopoutPage"), "TicketChecklistPopoutPage");
const SlaLogPage = lazyRouteComponent(() => import("@/pages/sla/SlaLogPage"), "SlaLogPage");
const SearchPage = lazyRouteComponent(() => import("@/pages/search/SearchPage"), "SearchPage");
const KbHomePage = lazyRouteComponent(() => import("@/pages/kb/KbHomePage"), "KbHomePage");
const KbSectionPage = lazyRouteComponent(() => import("@/pages/kb/KbSectionPage"), "KbSectionPage");
const KbArticlePage = lazyRouteComponent(() => import("@/pages/kb/KbArticlePage"), "KbArticlePage");
const KbArticleEditPage = lazyRouteComponent(() => import("@/pages/kb/KbArticleEditPage"), "KbArticleEditPage");
const KnowledgeBaseSettingsPage = lazyRouteComponent(() => import("@/pages/settings/KnowledgeBaseSettingsPage"), "KnowledgeBaseSettingsPage");
const TimesheetPage = lazyRouteComponent(() => import("@/pages/timesheet/TimesheetPage"), "TimesheetPage");
const ReportingSettingsPage = lazyRouteComponent(() => import("@/pages/settings/ReportingSettingsPage"), "ReportingSettingsPage");
const TimesheetSettingsPage = lazyRouteComponent(() => import("@/pages/settings/TimesheetSettingsPage"), "TimesheetSettingsPage");
const ActivityFeedPage = lazyRouteComponent(() => import("@/pages/activity/ActivityFeedPage"), "ActivityFeedPage");
const SignaturesSettingsPage = lazyRouteComponent(() => import("@/pages/settings/SignaturesSettingsPage"), "SignaturesSettingsPage");
const FeedbackPage = lazyRouteComponent(() => import("@/pages/feedback/FeedbackPage"), "FeedbackPage");
const FeedbackSettingsPage = lazyRouteComponent(() => import("@/pages/settings/FeedbackSettingsPage"), "FeedbackSettingsPage");
// Mobile web (/m): its own lazy chunk so desktop users never download it.
const mobileRoutes = () => import("@/mobile/MobileRoutes");
const MobileShell = lazyRouteComponent(mobileRoutes, "MobileShell");
const MobileViewsPage = lazyRouteComponent(mobileRoutes, "MobileViewsPage");
const MobileViewTicketsRoute = lazyRouteComponent(mobileRoutes, "MobileViewTicketsRoute");
const MobileTicketRoute = lazyRouteComponent(mobileRoutes, "MobileTicketRoute");
const MobileSearchRoute = lazyRouteComponent(mobileRoutes, "MobileSearchRoute");
const MobileMentionsPage = lazyRouteComponent(mobileRoutes, "MobileMentionsPage");
const MobileMePage = lazyRouteComponent(mobileRoutes, "MobileMePage");
const MobileNotFound = lazyRouteComponent(mobileRoutes, "MobileNotFound");

// The router reads the "current role" outside of React here (for the
// beforeLoad gate). The auth store is populated by bootstrapAuth() in
// main.tsx before the router mounts, so these reads always see real state.
// A session that still owes its TOTP challenge (amr "mfa-pending") is NOT
// treated as authenticated for app routes — the server rejects it anyway, so
// letting it paint the shell would just 403 every data call. Such a user is
// bounced to /login, where the page resumes the 2FA step.
function authedUser() {
  const { user } = authStore.get();
  if (!user || user.amr === "mfa-pending") return null;
  return user;
}

function authGate(allowed: readonly Role[]) {
  return ({ location }: { location: { pathname: string } }) => {
    const user = authedUser();
    if (user === null) {
      throw redirect({ to: "/login", search: { from: location.pathname } });
    }
    if (!allowed.includes(user.role)) {
      throw redirect({ to: "/" });
    }
  };
}

function anyAuthenticatedGate() {
  return ({ location }: { location: { pathname: string } }) => {
    if (!authedUser()) {
      throw redirect({ to: "/login", search: { from: location.pathname } });
    }
    // v0.1.0 — customers have their own shell; the agent routes that accept
    // "any authenticated user" (dashboard) bounce them to the portal.
    if (authedUser()?.role === "Customer") {
      throw redirect({ to: "/portal" });
    }
  };
}

// v0.1.0 — customer-portal gate. Since the cookie split (v0.1.1) the portal
// session lives in portalAuthStore (fed by /api/portal/auth/me), never in
// the staff authStore. A portal session is usable once the TOTP step
// completed ("pwd+mfa" — mirrors the server-side RequireCustomer whitelist)
// or when it is an admin's read-only shadow view ("impersonated"); pending
// sessions resume on /portal/login. Agents/admins without a portal session
// who wander into /portal go back to the agent app.
function portalUser() {
  const { user } = portalAuthStore.get();
  if (!user) return null;
  if (user.amr !== "pwd+mfa" && !user.impersonated) return null;
  return user;
}

function portalGate() {
  return ({ location }: { location: { pathname: string } }) => {
    if (!portalUser()) {
      const { user } = authStore.get();
      if (user && user.role !== "Customer") {
        throw redirect({ to: "/" });
      }
      throw redirect({ to: "/portal/login", search: { from: location.pathname } });
    }
  };
}

/// Anonymous portal pages (sign-in, registration, token links).
const PORTAL_PUBLIC_PATHS = new Set([
  "/portal/login",
  "/portal/register",
  "/portal/verify-email",
  "/portal/forgot-password",
  "/portal/reset-password",
  "/portal/invitation",
]);

function isPortalPath(path: string): boolean {
  return path === "/portal" || path.startsWith("/portal/");
}

const UNAUTHENTICATED_PATHS = new Set(["/login", "/setup"]);

/// Paths reachable without a session. Everything else — including unknown /
/// not-found paths that fall through to the root's notFoundComponent — requires
/// authentication, so an anonymous visitor bounces to /login instead of seeing
/// the app shell. The server-side authorization policies remain the actual
/// security boundary (every data endpoint returns 401); this just stops the
/// client from painting the shell + role chrome for a logged-out visitor.
function isPublicPath(path: string): boolean {
  if (UNAUTHENTICATED_PATHS.has(path)) return true;
  if (PORTAL_PUBLIC_PATHS.has(path)) return true;
  if (path.startsWith("/intake/")) return true;
  if (path.startsWith("/surveys/")) return true;
  if (path.startsWith("/kb/public/")) return true;
  if (path.startsWith("/campaign-answer/")) return true;
  if (path.startsWith("/mail-preferences/")) return true;
  if (path.startsWith("/mail-ticket/")) return true;
  if (path.startsWith("/subscribe/")) return true;
  return false;
}

/// Routes that render OUTSIDE AppShell — no sidebar, no CriticalBanner.
/// Used for the pop-out compose window so the agent can park it next to
/// the main tab with just the form visible. Public tokenised intake-form
/// fills also land here — the customer has no session and never sees the
/// agent UI.
function isBareRoute(path: string): boolean {
  if (UNAUTHENTICATED_PATHS.has(path)) return true;
  // v0.1.0 — the customer portal has its own shell (PortalShell on the
  // /portal layout route); nothing under /portal ever renders the agent shell.
  if (isPortalPath(path)) return true;
  // Mobile web has its own shell (MobileShell on the /m layout route).
  if (isMobilePath(path)) return true;
  if (path.endsWith("/compose")) return true;
  // v0.0.103 — checklist pop-out window (same second-screen workflow).
  if (/^\/tickets\/[^/]+\/checklists$/.test(path)) return true;
  if (path.startsWith("/intake/")) return true;
  if (path.startsWith("/surveys/")) return true;
  if (path.startsWith("/kb/public/")) return true;
  if (path.startsWith("/campaign-answer/")) return true;
  if (path.startsWith("/mail-preferences/")) return true;
  if (path.startsWith("/mail-ticket/")) return true;
  if (path.startsWith("/subscribe/")) return true;
  return false;
}

// Route modules are module-level lazy components, so this file is not a fast-refresh boundary.
// eslint-disable-next-line react-refresh/only-export-components
function RootLayout() {
  const path = useRouterState({ select: (s) => s.location.pathname });
  if (isBareRoute(path)) {
    return <Outlet />;
  }
  return <AppShell />;
}

const rootRoute = createRootRoute({
  beforeLoad: async ({ location }) => {
    const { setupAvailable, user } = authStore.get();
    const path = location.pathname;
    // Hard-gate the setup wizard: it's only reachable while the users table
    // is empty. Once an admin exists, every visit to /setup bounces to /login.
    if (setupAvailable && path !== "/setup") {
      throw redirect({ to: "/setup" });
    }
    if (!setupAvailable && path === "/setup") {
      throw redirect({ to: user ? "/" : "/login" });
    }
    // Require a session for every non-public path. Without this, an unknown
    // path (e.g. /123) matches no child route and falls through to the
    // notFoundComponent below, which renders INSIDE the AppShell — exposing the
    // shell + role chrome to an anonymous visitor. Per-route gates only cover
    // declared routes; this closes the not-found gap. Public paths (login,
    // setup, tokenised intake/survey links) stay exempt.
    if (!isPublicPath(path)) {
      if (isPortalPath(path)) {
        // v0.1.1 fix — the portal rides its own session store since the
        // cookie split; a customer has no staff session at all, so gating
        // portal paths on authedUser() bounced every signed-in customer
        // (fresh 2FA enrollment included) straight back to the portal login.
        if (!portalUser()) {
          throw redirect({ to: "/portal/login", search: { from: path } });
        }
      } else if (!authedUser()) {
        throw redirect({ to: "/login", search: { from: path } });
      }
    }
    // A signed-in customer never sees the agent shell: anything outside the
    // portal (incl. the not-found fallback) goes to /portal. The portal
    // routes run their own gate.
    if (!isPortalPath(path) && !isPublicPath(path) && authedUser()?.role === "Customer") {
      throw redirect({ to: "/portal" });
    }
    // Mobile web: a staff session on a touch device (unless the admin
    // switched it off or this device chose desktop) lands on the /m view of
    // the page it asked for. Pages without a mobile view stay on desktop.
    const role = authedUser()?.role;
    if (role === "Agent" || role === "Admin") {
      const target = isMobilePath(path)
        ? null
        : mobilePathFor(path, location.searchStr, location.hash ? `#${location.hash}` : "");
      if (target && (await shouldUseMobile())) throw redirect({ href: target, replace: true });
    }
  },
  component: RootLayout,
  notFoundComponent: () => (
    <StubPage
      title="Not found"
      description="This page does not exist (or you do not have access)."
      comingIn=""
    />
  ),
});

// stubForPath was used by the v0.0.x KB placeholder before the real KB routes
// landed; kept around in case future placeholders need it. Inline if revived.

const loginRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/login",
  component: LoginPage,
});

const setupRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/setup",
  component: SetupWizardPage,
});

// v0.1.0 — customer portal. Anonymous pages are plain root children (bare,
// no shell); the signed-in part hangs off the /portal layout route whose
// component is the PortalShell.
const portalLoginRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/login",
  component: PortalLoginPage,
});
const portalRegisterRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/register",
  component: PortalRegisterPage,
});
const portalVerifyEmailRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/verify-email",
  component: PortalVerifyEmailPage,
});
const portalForgotPasswordRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/forgot-password",
  component: PortalForgotPasswordPage,
});
const portalResetPasswordRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/reset-password",
  component: PortalResetPasswordPage,
});
const portalInvitationRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/invitation",
  component: PortalInvitationPage,
});
const portalRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal",
  beforeLoad: portalGate(),
  component: PortalShell,
});
const portalIndexRoute = createRoute({
  getParentRoute: () => portalRoute,
  path: "/",
  component: PortalTicketsPage,
});
const portalNewTicketRoute = createRoute({
  getParentRoute: () => portalRoute,
  path: "tickets/new",
  component: PortalNewTicketPage,
});
const portalTicketDetailRoute = createRoute({
  getParentRoute: () => portalRoute,
  path: "tickets/$ticketId",
  component: function PortalTicketDetailRoute() {
    const { ticketId } = portalTicketDetailRoute.useParams();
    return <PortalTicketDetailPage ticketId={ticketId} />;
  },
});
const portalAccountRoute = createRoute({
  getParentRoute: () => portalRoute,
  path: "account",
  component: PortalAccountPage,
});

const dashboardRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/",
  beforeLoad: (ctx) => {
    anyAuthenticatedGate()(ctx);
  },
  component: DashboardPage,
});

const ticketsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/tickets",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: TicketListPage,
});

const ticketDetailRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/tickets/$ticketId",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function TicketDetailRoute() {
    const { ticketId } = ticketDetailRoute.useParams();
    return <TicketDetailPage ticketId={ticketId} />;
  },
});

// Pop-out compose window. Rendered outside AppShell (see RootLayout) so
// the agent can park it as a second browser window and keep the main
// tab on the activity feed.
const ticketComposeRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/tickets/$ticketId/compose",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function TicketComposeRoute() {
    const { ticketId } = ticketComposeRoute.useParams();
    return <TicketComposePage ticketId={ticketId} />;
  },
});

// v0.0.103 — pop-out checklist window. Rendered outside AppShell (see
// RootLayout) so the agent can park it on a second screen while working
// the ticket in the main tab.
const ticketChecklistPopoutRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/tickets/$ticketId/checklists",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function TicketChecklistPopoutRoute() {
    const { ticketId } = ticketChecklistPopoutRoute.useParams();
    return <TicketChecklistPopoutPage ticketId={ticketId} />;
  },
});

const searchRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/search",
  beforeLoad: authGate(["Agent", "Admin"]),
  validateSearch: (raw: Record<string, unknown>): {
    q?: string;
    type?: string;
    offset?: number;
    sort?: string;
    deep?: boolean;
  } => ({
    q: typeof raw.q === "string" ? raw.q : undefined,
    deep: raw.deep === true || raw.deep === "true" ? true : undefined,
    type: typeof raw.type === "string" ? raw.type : undefined,
    offset: typeof raw.offset === "string" ? Number(raw.offset) : (raw.offset as number | undefined),
    sort: typeof raw.sort === "string" ? raw.sort : undefined,
  }),
  component: SearchPage,
});

const slaLogRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/sla-log",
  beforeLoad: authGate(["Admin"]),
  component: SlaLogPage,
});

// v0.0.35 — Timesheet feature. Role gate keeps customers out; the actual
// "do they have the flag" check is in the sidebar visibility filter and
// inside the page itself for Tab 2/3. A direct /timesheet visit by an
// agent without the flag renders Tab 1 anyway — they just have no nav
// item to reach it. We do not redirect because admins audit-debugging
// "what does the page render for me without the flag" should work.
const timesheetRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/timesheet",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: TimesheetPage,
});

// Standalone Knowledge Base. Customers have no access in v0.0.31; the
// public-portal tier lands in v0.1.x with its own slug-based routing.
const kbRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/kb",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: KbHomePage,
});

const kbSectionRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/kb/sections/$sectionId",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function KbSectionRoute() {
    const { sectionId } = kbSectionRoute.useParams();
    return <KbSectionPage sectionId={sectionId} />;
  },
});

const kbArticleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/kb/articles/$articleId",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function KbArticleRoute() {
    const { articleId } = kbArticleRoute.useParams();
    return <KbArticlePage articleId={articleId} />;
  },
});

const kbArticleEditRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/kb/articles/$articleId/edit",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function KbArticleEditRoute() {
    const { articleId } = kbArticleEditRoute.useParams();
    return <KbArticleEditPage articleId={articleId} />;
  },
});

// New-article path uses ?sectionId=… so the editor pre-selects the
// originating section. URL-state is preferred over component-state so the
// page survives a refresh / shared link without losing context.
type KbNewArticleSearch = { sectionId?: string };
const kbArticleNewRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/kb/articles/new",
  beforeLoad: authGate(["Agent", "Admin"]),
  validateSearch: (raw: Record<string, unknown>): KbNewArticleSearch => ({
    sectionId: typeof raw.sectionId === "string" ? raw.sectionId : undefined,
  }),
  component: function KbNewArticleRoute() {
    const search = kbArticleNewRoute.useSearch();
    return <KbArticleEditPage articleId={null} initialSectionId={search.sectionId} />;
  },
});

const profileRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/profile",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: ProfilePage,
});

// v0.0.42 — Activity feed. Agent + Admin role gate; the
// activity_feed_enabled per-user flag is enforced server-side
// (endpoints return 403 when off, hub never enrolls the connection),
// so a manual /activity visit by a flag-off user shows the empty/error
// states from the page instead of 404. The sidebar entry hides itself
// when the flag is off so the user does not see a dead link.
const activityFeedRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/activity",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: ActivityFeedPage,
});

// v0.0.52 — Assets page (Tactical RMM mirror). Same gate pattern as
// Activity feed: Agent + Admin role gate at the route, per-user
// `assets_enabled` flag enforced both server-side (RequireAgent on
// /api/assets and the per-user flag on /auth/me) and via the sidebar
// hide so a flag-off user never sees a dead link.
// v0.1.10 — `tab` picks Assets vs Remote Desktop; `client` (a TRMM client
// id) opens that client's notes on the Remote Desktop tab (global-search
// deep-link).
const assetsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/assets",
  beforeLoad: authGate(["Agent", "Admin"]),
  validateSearch: (raw: Record<string, unknown>): {
    tab?: "remote-desktop";
    client?: number;
  } => ({
    tab: raw.tab === "remote-desktop" ? "remote-desktop" : undefined,
    client:
      typeof raw.client === "string" && /^\d+$/.test(raw.client)
        ? Number(raw.client)
        : typeof raw.client === "number"
          ? raw.client
          : undefined,
  }),
  component: AssetsPage,
});

// v0.0.59 — Orders overview (Adsolut ERP mirror). Same gate pattern as
// Assets: Agent + Admin role gate at the route, per-user
// `adsolut_orders_enabled` flag enforced server-side (RequireAgent on
// /api/orders + the per-user flag on /auth/me) and via the sidebar hide.
const ordersRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/orders",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: OrdersPage,
});

// v0.0.12 stap 4 — history of @@-mentions received by the caller.
// Agent+Admin only; customers never receive mentions in this release.
// v0.0.69 — Statistics page (light tile builder). Same gate pattern as
// Assets/Orders: Agent + Admin role gate at the route, per-user
// `statistics_read` flag enforced server-side (RequireAgent + flag check on
// /api/statistics) and via the sidebar hide so a flag-off user never sees a
// dead link.
const statisticsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/statistics",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: StatisticsPage,
});

// v0.1.54 — Back office forms work list. Agent + Admin role gate plus the
// per-user `backoffice_forms_enabled` flag (via /auth/me); every
// /api/backoffice-forms endpoint re-checks the flag. `?form=<id>` opens one.
const backofficeFormsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/backoffice-forms",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.backofficeFormsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: lazyRouteComponent(() => import("@/pages/backoffice-forms/BackofficeFormsPage"), "BackofficeFormsPage"),
});

// v0.1.59 — Order Management (TD SYNNEX orders). Agent + Admin role gate plus
// the per-user `order_management_enabled` flag (via /auth/me); every
// /api/order-management endpoint re-checks the flag. `?order=<id>` opens one.
const orderManagementRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/order-management",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.orderManagementEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: lazyRouteComponent(() => import("@/pages/order-management/OrderManagementPage"), "OrderManagementPage"),
});

// v0.1.67 — Campaigns (bulk mail, one mail per ticket). Agent + Admin role
// gate plus the per-user `campaigns_enabled` flag (via /auth/me); every
// /api/campaigns endpoint re-checks the flag.
function campaignsGate(args: { location: { pathname: string } }) {
  authGate(["Agent", "Admin"])(args);
  if (!authedUser()?.campaignsEnabled) {
    throw redirect({ to: "/" });
  }
}
const campaignsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/campaigns",
  beforeLoad: campaignsGate,
  component: lazyRouteComponent(() => import("@/pages/campaigns/CampaignsPage"), "CampaignsPage"),
});
// v0.1.67 (phase 3) — the Maintenance planner; same flag as Campaigns.
const maintenanceRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/maintenance",
  beforeLoad: campaignsGate,
  component: lazyRouteComponent(() => import("@/pages/maintenance/MaintenancePage"), "MaintenancePage"),
});
// Calendar schedules — recurring weekly Outlook appointments. Agent + Admin
// plus the per-user `calendar_schedules_enabled` flag; every
// /api/calendar-schedules endpoint re-checks it.
const schedulesRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/schedules",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.calendarSchedulesEnabled) throw redirect({ to: "/" });
  },
  component: lazyRouteComponent(() => import("@/pages/schedules/SchedulesPage"), "SchedulesPage"),
});
// Marketing — the separate address list. Agent + Admin plus the per-user
// `marketing_enabled` flag; every /api/marketing endpoint re-checks it.
const marketingRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/marketing",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.marketingEnabled) throw redirect({ to: "/" });
  },
  component: lazyRouteComponent(() => import("@/pages/marketing/MarketingPage"), "MarketingPage"),
});
const marketingTemplateRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/marketing/templates/$templateId",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.marketingEnabled) throw redirect({ to: "/" });
  },
  component: lazyRouteComponent(() => import("@/pages/marketing/MarketingTemplatePage"), "MarketingTemplatePage"),
});
const marketingMailingRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/marketing/mailings/$mailingId",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.marketingEnabled) throw redirect({ to: "/" });
  },
  component: lazyRouteComponent(() => import("@/pages/marketing/MarketingMailingPage"), "MarketingMailingPage"),
});
const campaignDetailRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/campaigns/$campaignId",
  beforeLoad: campaignsGate,
  component: lazyRouteComponent(() => import("@/pages/campaigns/CampaignDetailPage"), "CampaignDetailPage"),
});

// v0.1.13 — Insights reporting dashboard. Agent + Admin role gate plus the
// per-user `insights_enabled` flag (server-sourced via /auth/me); every
// /api/insights endpoint re-checks the flag. Lazy-loaded so the chart library
// only ships to users who open the page.
const insightsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/insights",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.insightsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: lazyRouteComponent(() => import("@/pages/insights/InsightsPage"), "InsightsPage"),
});

// v0.0.76 — Contracts hub (tile launcher; modules land later). Agent + Admin
// role gate plus the per-user `contracts_enabled` flag, checked here as well
// as in the sidebar hide: the page has no backend surface yet, so the route
// gate is what keeps a flag-off user from deep-linking to it. The flag is
// server-sourced via /auth/me.
const contractsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contracts",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.contractsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: ContractsPage,
});

// Contract Articles — first live module behind the Contracts hub (Adsolut
// article-catalogue mirror). Same contracts_enabled gate as the hub; the
// /api/contracts/articles endpoints carry RequireAgent + an in-handler flag
// check, so this route gate is UI-side defence-in-depth.
const contractArticlesRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contracts/articles",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.contractsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: ContractArticlesPage,
});

// Contracts overview — second live module behind the Contracts hub (Adsolut
// contracts mirror). Same contracts_enabled gate; the /api/contracts/overview
// endpoints carry RequireAgent + an in-handler flag check server-side.
const contractsOverviewRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contracts/overview",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.contractsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: ContractsOverviewPage,
});

// Microsoft 365 matching — third live module behind the Contracts hub. Lists
// companies whose contracts reference admin-curated "M365-related" Adsolut
// articles. Same contracts_enabled gate; the /api/contracts/m365 endpoints
// carry RequireAgent + an in-handler flag check server-side.
const contractM365Route = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contracts/m365-matching",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.contractsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: ContractM365Page,
});

// Contract settings — report templates and reporting contacts. Same
// contracts_enabled gate as the hub; backend endpoints re-check server-side.
const contractsSettingsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contracts/settings",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.contractsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: ContractsSettingsPage,
});

// One company's synced Microsoft 365 mailboxes (reached from the matching list).
// Same contracts_enabled gate as the list; the mailbox endpoint re-checks it.
const contractM365CompanyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contracts/m365-matching/$companyId",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    if (!authedUser()?.contractsEnabled) {
      throw redirect({ to: "/" });
    }
  },
  component: function ContractM365CompanyRoute() {
    const { companyId } = contractM365CompanyRoute.useParams();
    return <ContractM365CompanyPage companyId={companyId} />;
  },
});

// Employee Feedback board. Agent + Admin role gate plus either per-user
// feedback flag (full `feedback_enabled` or restricted `feedback_own_only`).
// The backend /api/feedback endpoints carry RequireAgent + the same scope check.
const feedbackRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/feedback",
  beforeLoad: (args) => {
    authGate(["Agent", "Admin"])(args);
    const u = authedUser();
    if (!u?.feedbackEnabled && !u?.feedbackOwnOnly) {
      throw redirect({ to: "/" });
    }
  },
  component: FeedbackPage,
});

const profileMentionsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/profile/mentions",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: MentionHistoryPage,
});

// v0.1.54 — history of the group tags of the user's groups.
const profileGroupTagsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/profile/group-tags",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: lazyRouteComponent(() => import("@/pages/profile/GroupTagHistoryPage"), "GroupTagHistoryPage"),
});

// Parent route renders the master-detail layout (secondary nav rail + Outlet).
// Each section is a child route so every category has its own URL and the
// back-button / deep-linking work naturally.
const settingsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/settings",
  beforeLoad: authGate(["Admin"]),
  component: SettingsLayout,
});

// Bare /settings bounces to the first section so the content area is never
// empty when the user clicks "Settings" in the main sidebar.
const settingsIndexRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "/",
  beforeLoad: () => {
    throw redirect({ to: "/settings/general" });
  },
  component: () => null,
});

// Sections are declared statically so TanStack Router can infer each literal
// path into the typed route union — needed so `redirect({ to: "/settings/general" })`
// type-checks.
const settingsGeneralRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "general",
  component: GeneralSettingsPage,
});

const settingsPortalRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "portal",
  component: PortalSettingsPage,
});

const settingsMailRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "mail",
  component: MailSettingsPage,
});

const settingsSlaRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "sla",
  component: SlaSettingsPage,
});

const settingsIntakeFormsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "intake-forms",
  component: IntakeFormsSettingsPage,
});

const settingsTemplatesRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "templates",
  component: TemplatesSettingsPage,
});

const settingsSignaturesRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "signatures",
  component: SignaturesSettingsPage,
});

// v0.0.38 — survey designer + results
const settingsSurveysRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "surveys",
  component: SurveysSettingsPage,
});

const settingsSurveyEditorRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "surveys/$surveyId",
  component: function SettingsSurveyEditorRoute() {
    const { surveyId } = settingsSurveyEditorRoute.useParams();
    return <SurveyEditorPage surveyId={surveyId} />;
  },
});

const settingsSurveyNewRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "surveys-new",
  component: function SettingsSurveyNewRoute() {
    return <SurveyEditorPage surveyId={null} />;
  },
});

const settingsSurveyResultsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "surveys/$surveyId/results",
  component: function SettingsSurveyResultsRoute() {
    const { surveyId } = settingsSurveyResultsRoute.useParams();
    return <SurveyResultsPage surveyId={surveyId} />;
  },
});

const settingsTriggersRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "triggers",
  component: TriggersSettingsPage,
});

const settingsKnowledgeBaseRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "knowledge-base",
  component: KnowledgeBaseSettingsPage,
});

const settingsTimesheetRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "timesheet",
  component: TimesheetSettingsPage,
});

// v0.0.96 — Reporting API (key-gated machine-to-machine statistics)
const settingsReportingRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "reporting",
  component: ReportingSettingsPage,
});

// Deep-link from global search and run-history "edit" button. Renders the
// list page with the editor pre-opened on the requested trigger.
const settingsTriggerDetailRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "triggers/$triggerId",
  component: function SettingsTriggerDetailRoute() {
    const { triggerId } = settingsTriggerDetailRoute.useParams();
    return <TriggersSettingsPage initialEditId={triggerId} />;
  },
});

const settingsTriggerRunsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "triggers/$triggerId/runs",
  component: function SettingsTriggerRunsRoute() {
    const { triggerId } = settingsTriggerRunsRoute.useParams();
    return <TriggerRunsPage triggerId={triggerId} />;
  },
});

const settingsIntegrationsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations",
  component: IntegrationsSettingsPage,
});

const settingsAdsolutIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/adsolut",
  component: AdsolutIntegrationPage,
});

// v0.0.34 — Telavox call-popup integration. Admin-only; route sits next to
// /settings/integrations/adsolut so both detail pages share the same
// breadcrumb back to /settings/integrations.
const settingsTelavoxIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/telavox",
  component: TelavoxIntegrationPage,
});

// v0.0.41 — Zammad migration link. Admin-only; phase 1 only ships
// connectivity (base URL, token, test connection) — ticket picker,
// dry-run and import surface here in later phases.
const settingsZammadIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/zammad",
  component: ZammadIntegrationPage,
});

// v0.0.52 — Tactical RMM integration. Admin-only. Houses base URL,
// API key, enable toggle, sync interval, manual sync trigger, client
// mappings UI and the integration_audit log reader.
const settingsTrmmIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/trmm",
  component: TrmmIntegrationPage,
});

// v0.0.77 — Microsoft 365 customer-tenant reader. Admin-only. Houses the
// shared multi-tenant app credentials (tenant id, client id, client secret),
// the required Graph Application permissions + redirect URI an admin must
// register in Entra ID, a credential test, and the integration_audit reader.
const settingsM365IntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/m365",
  component: M365IntegrationPage,
});

// v0.0.78 — Sophos Central spam-filter matching. Admin-only. Houses the
// partner API credentials (client id + secret), the enable toggle, sync
// interval, a credential test, a manual sync trigger, the synced tenant list
// (with the resolved company match) and the integration_audit reader.
const settingsSophosIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/sophos",
  component: SophosIntegrationPage,
});

// v0.1.59 — TD SYNNEX (Order Management source). Admin-only: base/token URL,
// client id + secret, enable toggle, schedule, test, sync and the audit log.
const settingsTdSynnexIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/tdsynnex",
  component: lazyRouteComponent(() => import("@/pages/settings/TdSynnexIntegrationPage"), "TdSynnexIntegrationPage"),
});

// Veeam backup matching. Admin-only. Houses the VSPC connection (base URL +
// username + self-signed-TLS toggle), the password secret, the enable toggle,
// sync interval, a connection test and the integration_audit reader.
const settingsVeeamIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/veeam",
  component: VeeamIntegrationPage,
});

// Claude AI ticket-assist. Admin-only. Houses the Anthropic API key, ZDR
// confirmation gate, model/prompt/budget settings, and per-agent usage overview.
const settingsClaudeIntegrationRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/claude-ai",
  component: ClaudeIntegrationPage,
});

// v0.0.41 phase 3 — dry-run engine pages. Runs-list lives on its own
// URL so admins can deep-link to past runs from a separate tab; the
// detail page renders the per-ticket mapping verdict for one run.
const settingsZammadRunsListRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/zammad/runs",
  component: ZammadImportRunsListPage,
});
const settingsZammadRunDetailRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/zammad/runs/$runId",
  component: ZammadImportRunDetailPage,
});

// v0.0.30 — coverage overview page. URL-state filter (tab + bucket) keeps
// deep-links from the tile + back/forward navigation honest. All four
// keys are optional; the route component derives sensible defaults.
type AdsolutCoverageSearch = {
  tab?: "companies" | "contacts";
  bucket?: string;
  search?: string;
  page?: number;
};
const settingsAdsolutCoverageRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "integrations/adsolut/coverage",
  validateSearch: (raw: Record<string, unknown>): AdsolutCoverageSearch => ({
    tab: raw.tab === "contacts" ? "contacts" : raw.tab === "companies" ? "companies" : undefined,
    bucket: typeof raw.bucket === "string" ? raw.bucket : undefined,
    search: typeof raw.search === "string" ? raw.search : undefined,
    page: typeof raw.page === "string"
      ? Number(raw.page)
      : (raw.page as number | undefined),
  }),
  component: AdsolutCoveragePage,
});

const settingsFeedbackRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "feedback",
  component: FeedbackSettingsPage,
});

const settingsAuditRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "audit",
  component: AuditLogPage,
});

const settingsIpBlockingRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "ip-blocking",
  component: IpBlockingPage,
});

const settingsMailDiagnosticsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "mail-diagnostics",
  component: MailDiagnosticsPage,
});

const settingsHealthRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "health",
  component: HealthSettingsPage,
});

// v0.1.24 — Performance monitoring dashboard (admin-only like all of /settings).
// Lazy like Insights: Recharts and the dashboard only load when opened.
const settingsPerformanceRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "performance",
  component: lazyRouteComponent(() => import("@/pages/settings/performance/PerformancePage"), "PerformancePage"),
});

const settingsTicketsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "tickets",
  component: TicketsSettingsPage,
});

const settingsViewsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "views",
  component: ViewsSettingsPage,
});

const settingsQueueAccessRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "queue-access",
  component: QueueAccessSettingsPage,
});

const settingsUsersRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "users",
  component: UsersSettingsPage,
});

// Public tokenised intake form. Rendered outside AppShell (see RootLayout)
// so a customer without a session sees only the form. No beforeLoad gate
// because the server-side token validates the request; an invalid or
// expired token renders an in-page error state instead of redirecting.
const publicIntakeRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/intake/$token",
  component: function PublicIntakeRoute() {
    const { token } = publicIntakeRoute.useParams();
    return <PublicIntakeFormPage token={token} />;
  },
});

// v0.1.67 — public campaign answer link. Same bare-shell semantics as intake;
// the server-side token validates every request.
const publicCampaignAnswerRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/campaign-answer/$token",
  component: lazyRouteComponent(() => import("@/pages/campaigns/PublicCampaignAnswerRoute"), "PublicCampaignAnswerRoute"),
});

// Public mail preferences (unsubscribe) link of a marketing mail.
const publicMailPreferencesRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/mail-preferences/$token",
  component: lazyRouteComponent(() => import("@/pages/marketing/PublicMailPreferencesRoute"), "PublicMailPreferencesRoute"),
});

// The page behind a ticket button in a marketing mail.
const publicMailTicketRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/mail-ticket/$token/$blockId",
  component: lazyRouteComponent(() => import("@/pages/marketing/PublicMailTicketRoute"), "PublicMailTicketRoute"),
});

// The public sign-up form of Marketing, and the link in its confirmation mail.
const publicSubscribeRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/subscribe/$formId",
  component: lazyRouteComponent(() => import("@/pages/marketing/PublicSubscribeRoute"), "PublicSubscribeRoute"),
});
const publicSubscribeConfirmRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/subscribe/confirm/$token",
  component: lazyRouteComponent(() => import("@/pages/marketing/PublicSubscribeRoute"), "PublicSubscribeConfirmRoute"),
});

// v0.0.38 — public survey link. Same bare-shell semantics as intake.
const publicSurveyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/surveys/$token",
  component: function PublicSurveyRoute() {
    const { token } = publicSurveyRoute.useParams();
    return <PublicSurveyPage token={token} />;
  },
});

// v0.0.75 — public KB article reader. Same bare-shell semantics; the
// server only serves Published articles (and only while the admin toggle
// is on), so no beforeLoad gate is needed here.
const publicKbArticleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/kb/public/$articleId",
  component: function PublicKbArticleRoute() {
    const { articleId } = publicKbArticleRoute.useParams();
    return <PublicKbArticlePage articleId={articleId} />;
  },
});

const settingsViewGroupsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "view-groups",
  component: ViewGroupsSettingsPage,
});

const settingsCompaniesRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "companies",
  component: CompaniesSettingsPage,
});

const companyDetailRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/companies/$companyId",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function CompanyDetailRoute() {
    const { companyId } = companyDetailRoute.useParams();
    return <CompanyDetailPage companyId={companyId} />;
  },
});

const settingsContactsRoute = createRoute({
  getParentRoute: () => settingsRoute,
  path: "contacts",
  component: ContactsPage,
});

const contactDetailRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/contacts/$contactId",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: function ContactDetailRoute() {
    const { contactId } = contactDetailRoute.useParams();
    return <ContactDetailPage contactId={contactId} />;
  },
});

// ---- Mobile web (/m) — staff only, same API + authorization as desktop ----
const mobileRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/m",
  beforeLoad: authGate(["Agent", "Admin"]),
  component: MobileShell,
  notFoundComponent: MobileNotFound,
});
const mobileIndexRoute = createRoute({
  getParentRoute: () => mobileRoute,
  path: "/",
  component: MobileViewsPage,
});
const mobileViewRoute = createRoute({
  getParentRoute: () => mobileRoute,
  path: "views/$viewId",
  component: MobileViewTicketsRoute,
});
const mobileTicketRoute = createRoute({
  getParentRoute: () => mobileRoute,
  path: "tickets/$ticketId",
  component: MobileTicketRoute,
});
const mobileSearchRoute = createRoute({
  getParentRoute: () => mobileRoute,
  path: "search",
  validateSearch: (raw: Record<string, unknown>): { q?: string } => ({
    q: typeof raw.q === "string" ? raw.q : undefined,
  }),
  component: MobileSearchRoute,
});
const mobileMentionsRoute = createRoute({
  getParentRoute: () => mobileRoute,
  path: "mentions",
  component: MobileMentionsPage,
});
const mobileMeRoute = createRoute({
  getParentRoute: () => mobileRoute,
  path: "me",
  component: MobileMePage,
});

const routeTree = rootRoute.addChildren([
  loginRoute,
  setupRoute,
  portalLoginRoute,
  portalRegisterRoute,
  portalVerifyEmailRoute,
  portalForgotPasswordRoute,
  portalResetPasswordRoute,
  portalInvitationRoute,
  portalRoute.addChildren([portalIndexRoute, portalNewTicketRoute, portalTicketDetailRoute, portalAccountRoute]),
  mobileRoute.addChildren([
    mobileIndexRoute,
    mobileViewRoute,
    mobileTicketRoute,
    mobileSearchRoute,
    mobileMentionsRoute,
    mobileMeRoute,
  ]),
  dashboardRoute,
  ticketsRoute,
  ticketDetailRoute,
  ticketComposeRoute,
  ticketChecklistPopoutRoute,
  companyDetailRoute,
  contactDetailRoute,
  searchRoute,
  slaLogRoute,
  timesheetRoute,
  kbRoute,
  kbSectionRoute,
  kbArticleNewRoute,
  kbArticleRoute,
  kbArticleEditRoute,
  profileRoute,
  profileMentionsRoute,
  profileGroupTagsRoute,
  activityFeedRoute,
  assetsRoute,
  ordersRoute,
  statisticsRoute,
  insightsRoute,
  backofficeFormsRoute,
  orderManagementRoute,
  campaignsRoute,
  campaignDetailRoute,
  marketingRoute,
  marketingTemplateRoute,
  marketingMailingRoute,
  publicMailPreferencesRoute,
  publicMailTicketRoute,
  publicSubscribeRoute,
  publicSubscribeConfirmRoute,
  maintenanceRoute,
  schedulesRoute,
  publicCampaignAnswerRoute,
  contractsRoute,
  contractArticlesRoute,
  contractsOverviewRoute,
  contractM365Route,
  contractM365CompanyRoute,
  contractsSettingsRoute,
  feedbackRoute,
  settingsRoute.addChildren([
    settingsIndexRoute,
    settingsGeneralRoute,
    settingsPortalRoute,
    settingsMailRoute,
    settingsSlaRoute,
    settingsIntakeFormsRoute,
    settingsTemplatesRoute,
    settingsSignaturesRoute,
    settingsSurveysRoute,
    settingsSurveyNewRoute,
    settingsSurveyEditorRoute,
    settingsSurveyResultsRoute,
    settingsTriggersRoute,
    settingsTriggerDetailRoute,
    settingsTriggerRunsRoute,
    settingsKnowledgeBaseRoute,
    settingsTimesheetRoute,
    settingsReportingRoute,
    settingsFeedbackRoute,
    settingsIntegrationsRoute,
    settingsAdsolutIntegrationRoute,
    settingsAdsolutCoverageRoute,
    settingsTelavoxIntegrationRoute,
    settingsZammadIntegrationRoute,
    settingsZammadRunsListRoute,
    settingsZammadRunDetailRoute,
    settingsTrmmIntegrationRoute,
    settingsM365IntegrationRoute,
    settingsSophosIntegrationRoute,
    settingsTdSynnexIntegrationRoute,
    settingsVeeamIntegrationRoute,
    settingsClaudeIntegrationRoute,
    settingsTicketsRoute,
    settingsCompaniesRoute,
    settingsContactsRoute,
    settingsViewsRoute,
    settingsQueueAccessRoute,
    settingsUsersRoute,
    settingsViewGroupsRoute,
    settingsMailDiagnosticsRoute,
    settingsHealthRoute,
    settingsPerformanceRoute,
    settingsAuditRoute,
    settingsIpBlockingRoute,
  ]),
  publicIntakeRoute,
  publicSurveyRoute,
  publicKbArticleRoute,
]);

export const router = createRouter({
  routeTree,
  defaultPreload: "intent",
});

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}
