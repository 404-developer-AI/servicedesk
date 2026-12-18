import { request } from "@/lib/http";
import { MARKETING_KEY } from "@/lib/marketing-api";

/// The marketing mail designer: templates, preview, test mails and AI help.
/// The server turns a design into a mail, for the preview as well, so the
/// browser never builds mail HTML itself.

export type MailBlockType = "header" | "heading" | "text" | "callout" | "facts" | "steps" | "columns" | "image" | "imageText"
  | "button" | "ticket" | "divider" | "spacer";
/// The background of a block; none = white.
export type MailTone = "light" | "dark" | "accent";
export type MailAlign = "left" | "center" | "right";

/// One part of a facts, steps or columns block.
export interface MailBlockItem {
  icon?: string;
  title?: string;
  text?: string;
}

export interface MailBlock {
  id: string;
  type: MailBlockType;
  text?: string;
  html?: string;
  imageId?: string;
  alt?: string;
  url?: string;
  align?: MailAlign;
  /// Image: width in %. Header: width of the logo in pixels. Space: height in pixels.
  size?: number;
  side?: "left" | "right";
  /// Ticket button: where the ticket goes, its subject, and the text on the confirmation page.
  queueId?: string;
  title?: string;
  /// Header: the line below the title.
  note?: string;
  tone?: MailTone;
  /// Heading and line: "accent". Header: "inside" = the logo on the colour.
  variant?: "accent" | "inside";
  items?: MailBlockItem[];
}

export interface MailDesign {
  accentColor: string;
  backgroundColor: string;
  /// Missing in designs from before these existed.
  darkColor?: string;
  textColor?: string;
  blocks: MailBlock[];
}

export interface MailContent {
  subject: string;
  preheader: string;
  categoryId: string | null;
  design: MailDesign;
}

export interface MailTemplateSummary {
  id: string;
  name: string;
  subject: string;
  categoryId: string | null;
  updatedUtc: string;
  updatedBy: string | null;
}

export interface MailTemplate {
  id: string;
  name: string;
  version: number;
  content: MailContent;
}

export interface MailCheck {
  severity: "error" | "warning";
  message: string;
  blockId: string | null;
}

export interface MailPreviewResult {
  subject: string;
  html: string;
  text: string;
  checks: MailCheck[];
}

export type MailAiTask = "improve" | "shorten" | "translate" | "subjects";

export interface MailAiItem {
  id: string;
  kind: "heading" | "text" | "button";
  text: string;
}

export interface MailAiRequest {
  task: MailAiTask;
  instruction: string;
  language: string;
  subject: string;
  preheader: string;
  items: MailAiItem[];
}

export interface MailAiResult {
  subject: string;
  preheader: string;
  items: MailAiItem[];
  subjects: string[];
}

/// A web page the AI may use as the source of a mail.
export interface MailSourcePage {
  url: string;
  title: string;
  description: string;
  images: { alt: string; dataUrl: string }[];
}

export interface MailDesignRequest {
  briefing: string;
  /// What to change about `current`.
  wish: string;
  language: string;
  current: MailContent | null;
  pageUrl: string;
  linkToPage: boolean;
  imageIds: string[];
}

export interface MailLibraryImage {
  id: string;
  fileName: string;
  sizeBytes: number;
}

export const marketingTemplateKeys = {
  images: () => [...MARKETING_KEY, "images"] as const,
  list: () => [...MARKETING_KEY, "templates"] as const,
  detail: (id: string) => [...MARKETING_KEY, "template", id] as const,
  preview: (content: MailContent, withoutNames: boolean) => ["marketing-preview", content, withoutNames] as const,
};

const base = "/api/marketing";
const enc = encodeURIComponent;

export const marketingTemplatesApi = {
  list: () => request<{ items: MailTemplateSummary[] }>("GET", `${base}/templates`).then((r) => r.items),
  get: (id: string) => request<MailTemplate>("GET", `${base}/templates/${enc(id)}`),
  create: (name: string, content: MailContent) => request<{ id: string }>("POST", `${base}/templates`, { name, content }),
  update: (id: string, version: number, name: string, content: MailContent) =>
    request<{ version: number }>("PUT", `${base}/templates/${enc(id)}`, { name, version, content }),
  remove: (id: string) => request<void>("DELETE", `${base}/templates/${enc(id)}`),

  preview: (content: MailContent, withoutNames: boolean) =>
    request<MailPreviewResult>("POST", `${base}/preview`, { content, withoutNames }),
  sendTest: (content: MailContent, emails: string[]) => request<void>("POST", `${base}/test-mail`, { content, emails }),
  ai: (input: MailAiRequest) => request<MailAiResult>("POST", `${base}/ai`, input),
  aiPage: (url: string) => request<MailSourcePage>("POST", `${base}/ai/page`, { url }),
  aiDesign: (input: MailDesignRequest) => request<MailContent>("POST", `${base}/ai/design`, input),
  images: () => request<{ items: MailLibraryImage[] }>("GET", `${base}/images`).then((r) => r.items),
  uploadImage: (file: File) => {
    const form = new FormData();
    form.append("file", file);
    return request<{ id: string }>("POST", `${base}/images`, form);
  },
  imageUrl: (id: string) => `${base}/images/${enc(id)}`,
};
