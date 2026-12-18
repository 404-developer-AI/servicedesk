import { request } from "@/lib/http";
import { MARKETING_KEY, type Paged } from "@/lib/marketing-api";
import type { MailCheck, MailPreviewResult } from "@/lib/marketing-templates-api";

/// Marketing mailings: one template to one audience, and the answers that
/// need a person.

export type MailingState = "Draft" | "Active" | "Paused" | "Completed" | "Cancelled";
/// Resend = who did not react to an earlier mailing.
export type MailingAudience = "Everyone" | "Segment" | "Resend";

export interface Mailing {
  id: string;
  name: string;
  state: MailingState;
  templateId: string | null;
  audience: MailingAudience;
  segmentId: string | null;
  audienceLabel: string;
  subject: string;
  scheduledUtc: string | null;
  confirmedUtc: string | null;
  completedUtc: string | null;
  pausedCode: string | null;
  pausedReason: string;
  sentBy: string | null;
  updatedUtc: string;
  total: number;
  queued: number;
  sent: number;
  skipped: number;
  failed: number;
  cancelled: number;
  bounced: number;
  replied: number;
  autoReplied: number;
  /// Null while a draft follows the settings.
  trackOpens: boolean | null;
  trackClicks: boolean | null;
  resendOfId: string | null;
  resentById: string | null;
  opened: number;
  clicked: number;
  requested: number;
  unsubscribed: number;
  /// Null = no A/B test; the other test fields then mean nothing.
  testKind: MailingTestInput["kind"] | null;
  testSubject: string;
  testTemplateId: string | null;
  testPercent: number;
  testHours: number;
  testBy: MailingTestInput["winnerBy"];
  testWinner: "A" | "B" | null;
  testDecidedUtc: string | null;
}

/// Version A is the mailing's own template. At 100 percent there is no winner.
export interface MailingTestInput {
  kind: "Subject" | "Template";
  subject: string;
  templateId: string | null;
  percent: number;
  waitHours: number;
  winnerBy: "Clicks" | "Opens";
}

export interface MailingTestState {
  versions: {
    version: "A" | "B";
    subject: string;
    recipients: number;
    delivered: number;
    opened: number;
    clicked: number;
    replied: number;
    requested: number;
  }[];
  /// Recipients who wait for the winner.
  held: number;
  testOpen: number;
  /// Null until every test mail is out.
  decideUtc: string | null;
}

export interface MailingInput {
  name: string;
  templateId: string | null;
  audience: MailingAudience;
  segmentId: string | null;
  trackOpens?: boolean | null;
  trackClicks?: boolean | null;
  test?: MailingTestInput | null;
}

export function testInput(m: Mailing): MailingTestInput | null {
  return m.testKind && {
    kind: m.testKind, subject: m.testSubject, templateId: m.testTemplateId, percent: m.testPercent, waitHours: m.testHours, winnerBy: m.testBy,
  };
}

/// The choices of a draft, to change one of them.
export function mailingInput(mailing: Mailing): MailingInput {
  const { name, templateId, audience, segmentId, trackOpens, trackClicks } = mailing;
  return { name, templateId, audience, segmentId, trackOpens, trackClicks, test: testInput(mailing) };
}

/// "12%", or a dash when there is nothing to compare with.
export function share(part: number, whole: number): string {
  if (whole <= 0) return "—";
  const percent = (part / whole) * 100;
  return `${percent > 0 && percent < 10 ? percent.toFixed(1).replace(/\.0$/, "") : Math.round(percent)}%`;
}

export interface MailingLink {
  label: string;
  /// Null for a ticket button.
  url: string | null;
  people: number;
  clicks: number;
}

export interface MarketingListNumbers {
  total: number;
  reachable: number;
  added: number;
  unsubscribed: number;
}

export interface MailingCheck {
  templateVersion: number | null;
  testTemplateVersion: number | null;
  count: { total: number; blocked: number; optedOut: number; reachable: number } | null;
  checks: MailCheck[];
  tracking: { opens: boolean; clicks: boolean };
  threshold: number;
  ratePerMinute: number;
  maxPerDay: number;
  maxScheduleDays: number;
}

export interface MailingRecipient {
  id: string;
  email: string;
  name: string;
  state: "Queued" | "Sending" | "Sent" | "Skipped" | "Failed" | "Cancelled";
  skipReason: string | null;
  lastError: string;
  /// Null in a mailing with an A/B test = waits for the winner.
  variant: "A" | "B" | null;
  sentUtc: string | null;
  bounceKind: "Address" | "Refused" | "Sender" | null;
  bounceStatus: string | null;
  repliedUtc: string | null;
  autoRepliedUtc: string | null;
  replyTicketId: string | null;
  replyTicketNumber: number | null;
  openedUtc: string | null;
  clickedUtc: string | null;
  requestTicketId: string | null;
  requestTicketNumber: number | null;
}

export interface ReviewItem {
  id: string;
  fromAddress: string;
  fromName: string;
  subject: string;
  snippet: string;
  receivedUtc: string;
  reason: string;
  mailingName: string | null;
  mailingId: string | null;
}

export interface MarketingStatus {
  holdUntilUtc: string | null;
  holdReason: string;
  dailyLimitUntilUtc: string | null;
  review: number;
  paused: number;
  inboxPolledUtc: string | null;
  inboxError: string;
  replyQueueSet: boolean;
}

export const marketingMailingKeys = {
  list: () => [...MARKETING_KEY, "mailings"] as const,
  detail: (id: string) => [...MARKETING_KEY, "mailing", id] as const,
  check: (id: string) => [...MARKETING_KEY, "mailing", id, "check"] as const,
  preview: (id: string, version: "A" | "B") => [...MARKETING_KEY, "mailing", id, "preview", version] as const,
  test: (id: string) => [...MARKETING_KEY, "mailing", id, "test"] as const,
  recipients: (id: string, filter: string, q: string, page: number) => [...MARKETING_KEY, "mailing", id, "recipients", filter, q, page] as const,
  links: (id: string) => [...MARKETING_KEY, "mailing", id, "links"] as const,
  overview: () => [...MARKETING_KEY, "overview"] as const,
  status: () => [...MARKETING_KEY, "status"] as const,
  review: () => [...MARKETING_KEY, "review"] as const,
};

const base = "/api/marketing";
const enc = encodeURIComponent;
const one = (id: string) => `${base}/mailings/${enc(id)}`;

export const marketingMailingsApi = {
  list: () => request<{ items: Mailing[] }>("GET", `${base}/mailings`).then((r) => r.items),
  get: (id: string) => request<Mailing>("GET", one(id)),
  create: (input: MailingInput) => request<{ id: string }>("POST", `${base}/mailings`, input),
  update: (id: string, input: MailingInput) => request<void>("PUT", one(id), input),
  remove: (id: string) => request<void>("DELETE", one(id)),
  check: (id: string) => request<MailingCheck>("GET", `${one(id)}/check`),
  preview: (id: string, version: "A" | "B") => request<MailPreviewResult>("GET", `${one(id)}/preview?version=${version}`),
  test: (id: string) => request<MailingTestState>("GET", `${one(id)}/test`),
  chooseWinner: (id: string, version: "A" | "B") => request<void>("POST", `${one(id)}/winner`, { version }),
  send: (id: string, input: { templateVersion: number; testTemplateVersion: number | null; recipients: number; confirmed: boolean; scheduledUtc: string | null }) =>
    request<{ recipients: number }>("POST", `${one(id)}/send`, input),
  change: (id: string, action: "pause" | "resume" | "cancel") => request<void>("POST", `${one(id)}/${action}`),
  retry: (id: string) => request<{ retried: number }>("POST", `${one(id)}/retry`),
  recipients: (id: string, filter: string, q: string, page: number) =>
    request<Paged<MailingRecipient>>("GET", `${one(id)}/recipients?filter=${enc(filter)}&page=${page}&q=${enc(q.trim())}`),

  resend: (id: string) => request<{ id: string }>("POST", `${one(id)}/resend`),
  links: (id: string) => request<{ items: MailingLink[] }>("GET", `${one(id)}/links`).then((r) => r.items),
  overview: () => request<MarketingListNumbers>("GET", `${base}/overview`),

  status: () => request<MarketingStatus>("GET", `${base}/status`),
  review: () => request<{ items: ReviewItem[] }>("GET", `${base}/review`).then((r) => r.items),
  reviewTicket: (id: string) => request<{ ticketId: string }>("POST", `${base}/review/${enc(id)}/ticket`),
  reviewDismiss: (id: string) => request<void>("POST", `${base}/review/${enc(id)}/dismiss`),
};
