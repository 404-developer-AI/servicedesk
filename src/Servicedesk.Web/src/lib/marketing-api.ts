import { request } from "@/lib/http";

/// Marketing: a separate address list with tags, segments and unsubscribes.
/// Every route is gated server-side by the per-user `marketing_enabled` flag
/// (403 when off, admins included). Opt-outs and blocks belong to the e-mail
/// address, so they outlive a deleted or re-imported address.

export type ConsentBasis = "Consent" | "Customer" | "Other";
export type MarketingCategoryKind = "Marketing" | "Service";

export const CONSENT_LABELS: Record<ConsentBasis, string> = {
  Consent: "Gave consent",
  Customer: "Existing customer",
  Other: "Other reason",
};

export interface MarketingAddress {
  id: string;
  email: string;
  firstName: string;
  lastName: string;
  companyName: string;
  consentBasis: ConsentBasis;
  consentNote: string;
  source: "Manual" | "Import" | "Form";
  createdUtc: string;
  updatedUtc: string;
  tagIds: string[];
  optedOutOfAll: boolean;
  optedOutCategoryIds: string[];
  blockedReason: string | null;
}

export interface MarketingAddressInput {
  email: string;
  firstName: string;
  lastName: string;
  companyName: string;
  consentBasis: ConsentBasis;
  consentNote: string;
  tagIds: string[];
}

export interface MarketingTag {
  id: string;
  name: string;
  addressCount: number;
  segmentCount: number;
}

export interface TagRules {
  anyTagIds: string[];
  allTagIds: string[];
  noneTagIds: string[];
}

export interface MarketingSegment extends TagRules {
  id: string;
  name: string;
  description: string;
  addressCount: number;
}

export interface MarketingCategory {
  id: string;
  name: string;
  description: string;
  kind: MarketingCategoryKind;
  isActive: boolean;
}

export interface MarketingReach {
  total: number;
  blocked: number;
  categories: { categoryId: string; name: string; kind: MarketingCategoryKind; reachable: number }[];
}

export interface MarketingExclusion {
  email: string;
  optedOutOfAll: boolean;
  optedOutCategoryIds: string[];
  blockedReason: string | null;
  blockedNote: string | null;
  lastChangeUtc: string;
  onList: boolean;
}

export interface Paged<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export type AddressStatus = "all" | "optedout" | "blocked";

export interface AddressFilter {
  q: string;
  tagId: string | null;
  segmentId: string | null;
  status: AddressStatus;
  page: number;
}

export interface ImportMapping {
  email: number;
  firstName: number | null;
  lastName: number | null;
  companyName: number | null;
  tags: number | null;
}

export interface ImportInspection {
  headers: string[];
  sample: string[][];
  rows: number;
  /** `email` is -1 when no column was recognised. */
  mapping: ImportMapping;
}

export interface ImportOptions {
  target: "Addresses" | "OptOuts";
  mapping: ImportMapping;
  consentBasis: ConsentBasis | null;
  consentNote: string;
  tagIds: string[];
  overwriteExisting: boolean;
  dryRun: boolean;
}

export interface ImportReport {
  rows: number;
  added: number;
  existing: number;
  duplicates: number;
  invalid: number;
  alreadyOptedOut: number;
  alreadyBlocked: number;
  newTags: number;
  issues: { line: number; value: string; reason: string }[];
}

export interface MailPreferences {
  email: string;
  senderName: string;
  unsubscribedFromAll: boolean;
  categories: { id: string; name: string; description: string; unsubscribed: boolean }[];
  serviceCategories: { name: string; description: string }[];
}

export const MARKETING_KEY = ["marketing"] as const;
export const marketingKeys = {
  config: () => [...MARKETING_KEY, "config"] as const,
  addresses: (f: AddressFilter) => [...MARKETING_KEY, "addresses", f] as const,
  address: (id: string) => [...MARKETING_KEY, "address", id] as const,
  tags: () => [...MARKETING_KEY, "tags"] as const,
  segments: () => [...MARKETING_KEY, "segments"] as const,
  categories: () => [...MARKETING_KEY, "categories"] as const,
  reach: (r: TagRules) => [...MARKETING_KEY, "reach", r] as const,
  exclusions: (q: string, page: number) => [...MARKETING_KEY, "exclusions", q, page] as const,
};

const base = "/api/marketing";
const enc = encodeURIComponent;
const items = <T,>(r: { items: T[] }) => r.items;

function importForm(file: File, options?: ImportOptions): FormData {
  const form = new FormData();
  form.append("file", file);
  if (options) form.append("options", JSON.stringify(options));
  return form;
}

export function addressQuery(f: AddressFilter): string {
  const p = new URLSearchParams({ page: String(f.page), status: f.status });
  if (f.q.trim()) p.set("q", f.q.trim());
  if (f.tagId) p.set("tagId", f.tagId);
  if (f.segmentId) p.set("segmentId", f.segmentId);
  return p.toString();
}

/// The company look new mails start with.
export interface MarketingBrand {
  logoImageId: string | null;
  logoOnDark: boolean;
  logoAlt: string;
  accentColor: string;
  darkColor: string;
  textColor: string;
  backgroundColor: string;
}

export interface MarketingConfig {
  importMaxRows: number;
  importMaxFileMb: number;
  maxImagesKb: number;
  aiReady: boolean;
  brand: MarketingBrand;
}

export const marketingApi = {
  config: () => request<MarketingConfig>("GET", `${base}/config`),

  addresses: (f: AddressFilter) => request<Paged<MarketingAddress>>("GET", `${base}/addresses?${addressQuery(f)}`),
  address: (id: string) => request<MarketingAddress>("GET", `${base}/addresses/${enc(id)}`),
  createAddress: (input: MarketingAddressInput) => request<{ id: string }>("POST", `${base}/addresses`, input),
  updateAddress: (id: string, input: MarketingAddressInput) => request<void>("PUT", `${base}/addresses/${enc(id)}`, input),
  deleteAddress: (id: string) => request<void>("DELETE", `${base}/addresses/${enc(id)}`),
  changeTags: (ids: string[], addTagIds: string[], removeTagIds: string[]) =>
    request<{ updated: number }>("POST", `${base}/addresses/tags`, { ids, addTagIds, removeTagIds }),

  tags: () => request<{ items: MarketingTag[] }>("GET", `${base}/tags`).then(items),
  createTag: (name: string) => request<{ id: string }>("POST", `${base}/tags`, { name }),
  renameTag: (id: string, name: string) => request<void>("PUT", `${base}/tags/${enc(id)}`, { name }),
  deleteTag: (id: string) => request<void>("DELETE", `${base}/tags/${enc(id)}`),

  segments: () => request<{ items: MarketingSegment[] }>("GET", `${base}/segments`).then(items),
  saveSegment: (id: string | null, input: TagRules & { name: string; description: string }) =>
    request<{ id: string }>(id ? "PUT" : "POST", id ? `${base}/segments/${enc(id)}` : `${base}/segments`, input),
  deleteSegment: (id: string) => request<void>("DELETE", `${base}/segments/${enc(id)}`),
  reach: (rules: TagRules) => request<MarketingReach>("POST", `${base}/segments/reach`, rules),

  categories: () => request<{ items: MarketingCategory[] }>("GET", `${base}/categories`).then(items),
  createCategory: (input: { name: string; description: string; kind: MarketingCategoryKind }) =>
    request<{ id: string }>("POST", `${base}/categories`, input),
  updateCategory: (id: string, input: { name: string; description: string; isActive: boolean }) =>
    request<void>("PUT", `${base}/categories/${enc(id)}`, input),

  exclusions: (q: string, page: number) =>
    request<Paged<MarketingExclusion>>("GET", `${base}/exclusions?page=${page}&q=${enc(q.trim())}`),
  optOut: (email: string, categoryId: string | null) => request<void>("POST", `${base}/exclusions/opt-out`, { email, categoryId }),
  clearOptOuts: (email: string) => request<void>("POST", `${base}/exclusions/clear-opt-outs`, { email }),
  block: (email: string, note: string) => request<void>("POST", `${base}/exclusions/block`, { email, note }),
  unblock: (email: string) => request<void>("POST", `${base}/exclusions/unblock`, { email }),

  inspectImport: (file: File) => request<ImportInspection>("POST", `${base}/import/inspect`, importForm(file)),
  runImport: (file: File, options: ImportOptions) => request<ImportReport>("POST", `${base}/import`, importForm(file, options)),

  sendTestMail: (email: string) => request<void>("POST", "/api/admin/marketing/test-mail", { email }),
  logoUrl: "/api/admin/marketing/logo",
  uploadLogo: (file: File) => {
    const form = new FormData();
    form.append("file", file);
    return request<{ id: string }>("POST", "/api/admin/marketing/logo", form);
  },
};

/// The unsubscribe page. No session: the token in the URL is the credential.
export const mailPreferencesApi = {
  get: (token: string) => request<MailPreferences>("GET", `/api/marketing-preferences/${enc(token)}`, undefined, { credentials: "omit" }),
  save: (token: string, unsubscribeAll: boolean, unsubscribedCategoryIds: string[]) =>
    request<MailPreferences>("POST", `/api/marketing-preferences/${enc(token)}`,
      { unsubscribeAll, unsubscribedCategoryIds }, { credentials: "omit" }),
};

/// The page behind a ticket button. No session: the token in the URL is the credential.
export interface MailTicketPage {
  senderName: string;
  email: string;
  title: string;
  note: string;
  ticketNumber: number | null;
}

const ticketPath = (token: string, blockId: string) => `/api/marketing-links/${enc(token)}/ticket/${enc(blockId)}`;

export const mailTicketApi = {
  get: (token: string, blockId: string) => request<MailTicketPage>("GET", ticketPath(token, blockId), undefined, { credentials: "omit" }),
  request: (token: string, blockId: string, message: string) =>
    request<MailTicketPage>("POST", ticketPath(token, blockId), { message }, { credentials: "omit" }),
};
