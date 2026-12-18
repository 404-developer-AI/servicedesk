import {
  LayoutDashboard,
  Inbox,
  BookOpen,
  Clock,
  Settings,
  Timer,
  Activity,
  Server,
  ShoppingCart,
  BarChart3,
  ChartColumnStacked,
  FileSignature,
  MessageSquareText,
  ClipboardCheck,
  PackageSearch,
  Megaphone,
  Mails,
  Wrench,
  CalendarSync,
  type LucideIcon,
} from "lucide-react";
import type { Role } from "@/lib/roles";

export type NavSection = "main" | "footer";

export type NavItem = {
  label: string;
  to: string;
  icon: LucideIcon;
  roles: readonly Role[];
  comingIn: string;
  description: string;
  section: NavSection;
};

export const NAV_ITEMS: readonly NavItem[] = [
  {
    label: "Dashboard",
    to: "/",
    icon: LayoutDashboard,
    roles: ["Customer", "Agent", "Admin"],
    comingIn: "v0.0.13",
    description: "Live metrics, SLA health, ticket volume and team load at a glance.",
    section: "main",
  },
{
    label: "Open Tickets",
    to: "/tickets",
    icon: Inbox,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "The ticket queue — fast list, virtualized, search and bulk actions.",
    section: "main",
  },
  {
    label: "SLA log",
    to: "/sla-log",
    icon: Timer,
    roles: ["Admin"],
    comingIn: "",
    description: "Per-ticket timing — first-response and resolution with filters and date picker.",
    section: "main",
  },
  {
    label: "Knowledge Base",
    to: "/kb",
    icon: BookOpen,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Internal articles and runbooks with full-text search.",
    section: "main",
  },
  // v0.0.35 — per-user feature flag (`timesheet_enabled` /
  // `timesheet_manager`). The role gate stays on Agent+Admin; the actual
  // visibility filter on the flag lives in Sidebar.tsx so a user without
  // either flag never sees the item even though their role qualifies.
  {
    label: "Timesheet",
    to: "/timesheet",
    icon: Clock,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Daily time registration — own entries, ticket-linked, with manager overview for opted-in users.",
    section: "main",
  },
  // v0.0.42 — Activity feed. Role gate keeps customers out; the per-user
  // `activity_feed_enabled` flag visibility filter lives in Sidebar.tsx
  // so a user without the flag never sees this entry.
  {
    label: "Activity",
    to: "/activity",
    icon: Activity,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Append-only feed of every agent + admin action across the app, with filters and search.",
    section: "main",
  },
  // v0.0.52 — Assets. Mirrored from Tactical RMM (one TRMM install per
  // Servicedesk install). Role gate is Agent+Admin; the per-user
  // `assets_enabled` flag is checked in Sidebar.tsx, and the backend
  // /api/assets endpoints carry the matching RequireAgent policy.
  {
    label: "Assets",
    to: "/assets",
    icon: Server,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Servers and workstations mirrored from Tactical RMM, with filters for Windows build and online state.",
    section: "main",
  },
  // v0.0.59 — Orders (bestellingen). Mirrored from the Adsolut ERP
  // OrderInfos endpoint. Role gate is Agent+Admin; the per-user
  // `adsolut_orders_enabled` flag is checked in Sidebar.tsx, and the backend
  // /api/orders endpoints carry the matching RequireAgent policy. Sits
  // directly under Assets in the nav.
  {
    label: "Orders",
    to: "/orders",
    icon: ShoppingCart,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Adsolut orders (bestellingen) mirrored from the ERP — overview with per-order detail lines.",
    section: "main",
  },
  // v0.0.69 — Statistics (light tile builder). Role gate is Agent+Admin; the
  // per-user `statistics_read` flag is checked in Sidebar.tsx, and the backend
  // /api/statistics endpoints carry RequireAgent + the matching flag check.
  {
    label: "Statistics",
    to: "/statistics",
    icon: BarChart3,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Per-technician statistics tiles — worked hours and more, built and assigned by statistics builders.",
    section: "main",
  },
  // v0.1.54 — Back office forms (work list of forms submitted for back office
  // follow-up). Role gate Agent+Admin; the per-user `backoffice_forms_enabled`
  // flag is checked in Sidebar.tsx and the route gate, and /api/backoffice-forms
  // enforces it server-side.
  {
    label: "Back office forms",
    to: "/backoffice-forms",
    icon: ClipboardCheck,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Forms technicians submitted for back office follow-up — pick one up, handle it and note what was done.",
    section: "main",
  },
  // v0.1.59 — Order Management (TD SYNNEX orders). Role gate Agent+Admin; the
  // per-user `order_management_enabled` flag is checked in Sidebar.tsx and the
  // route gate, and /api/order-management enforces it server-side.
  {
    label: "Order Management",
    to: "/order-management",
    icon: PackageSearch,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Distributor orders from TD SYNNEX — status, expected ship dates, deliveries and the tickets they belong to.",
    section: "main",
  },
  // v0.1.67 — Campaigns (bulk mail: one mail per ticket, sent from its own
  // ticket). Role gate Agent+Admin; the per-user `campaigns_enabled` flag is
  // checked in navFlagGates.ts and the route gate, and /api/campaigns
  // enforces it server-side.
  {
    label: "Campaigns",
    to: "/campaigns",
    icon: Megaphone,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Mail many tickets at once — each mail personalised and sent from its own ticket — and follow up who answered.",
    section: "main",
  },
  // Marketing — a separate address list (never contacts or tickets) with
  // tags, segments and unsubscribes. Per-user flag `marketing_enabled`
  // (navFlagGates.ts, route gate, /api/marketing server-side).
  {
    label: "Marketing",
    to: "/marketing",
    icon: Mails,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "The marketing address list, separate from your contacts — import, tags, segments and unsubscribes.",
    section: "main",
  },
  // v0.1.67 (phase 3) — Maintenance planner. Same per-user flag as
  // Campaigns (navFlagGates.ts, route gate, /api/maintenance server-side).
  {
    label: "Maintenance",
    to: "/maintenance",
    icon: Wrench,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Recurring maintenance per customer device — a new ticket and a campaign mail ahead of every due date.",
    section: "main",
  },
  // Calendar schedules — recurring weekly appointments (e.g. the monitoring
  // duty) planned into the agents' Outlook calendars. Per-user flag
  // `calendar_schedules_enabled` (navFlagGates.ts, route gate, server-side).
  {
    label: "Schedules",
    to: "/schedules",
    icon: CalendarSync,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Recurring weekly appointments — pick a template, assign the agents and plan the whole week in Outlook.",
    section: "main",
  },
  // v0.1.13 — Insights (reporting dashboard). Role gate is Agent+Admin; the
  // per-user `insights_enabled` flag is checked in Sidebar.tsx and the
  // /insights route gate, and /api/insights enforces it server-side.
  {
    label: "Insights",
    to: "/insights",
    icon: ChartColumnStacked,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Reports on ticket intake — new tickets per day, week, month or year, per queue, exportable to PDF.",
    section: "main",
  },
  // v0.0.76 — Contracts. Tile hub for the upcoming contract modules
  // (contracts overview, Microsoft 365 matching, …). Role gate is
  // Agent+Admin; the per-user `contracts_enabled` flag is checked in
  // Sidebar.tsx and the /contracts route gate.
  {
    label: "Contracts",
    to: "/contracts",
    icon: FileSignature,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Contract management hub — contracts overview and Microsoft 365 matching modules.",
    section: "main",
  },
  // Per-user opt-in (feedback_enabled flag). Role gate is Agent+Admin; the
  // per-user flag is checked in Sidebar.tsx, and the backend /api/feedback
  // endpoints carry RequireAgent. Sits after Contracts in the nav.
  {
    label: "Feedback",
    to: "/feedback",
    icon: MessageSquareText,
    roles: ["Agent", "Admin"],
    comingIn: "",
    description: "Employee feedback board — inline-editable entries with rich text, work-point types and ticket links.",
    section: "main",
  },
  // Profile is reachable from the header avatar dropdown (top-right) and via
  // direct URL. Intentionally not in NAV_ITEMS so the primary nav and command
  // palette stay focused on workflow pages.
  {
    label: "Settings",
    to: "/settings",
    icon: Settings,
    roles: ["Admin"],
    comingIn: "v0.0.3",
    description: "App-wide configuration — grouped, searchable, audit-logged.",
    section: "footer",
  },
] as const;

export function visibleNavItems(role: Role, section: NavSection = "main"): readonly NavItem[] {
  return NAV_ITEMS.filter((item) => item.section === section && item.roles.includes(role));
}

export function findNavItem(path: string): NavItem | undefined {
  return NAV_ITEMS.find((item) => item.to === path);
}
