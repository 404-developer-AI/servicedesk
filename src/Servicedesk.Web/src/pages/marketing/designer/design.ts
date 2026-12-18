import type {
  MailAiItem, MailAiResult, MailBlock, MailBlockType, MailContent, MailDesign,
} from "@/lib/marketing-templates-api";

/// Pure helpers of the mail designer: blocks, starting points and the merge
/// of an AI answer.

export const BLOCK_LABELS: Record<MailBlockType, string> = {
  heading: "Heading",
  text: "Text",
  image: "Image",
  imageText: "Image with text",
  button: "Button",
  ticket: "Ticket button",
  divider: "Line",
  spacer: "Space",
};

export const MAX_BLOCKS = 60;

/// The part after | is used for addresses where the field is empty.
export const MAIL_TOKENS = [
  { token: "{{first_name|customer}}", label: "First name" },
  { token: "{{last_name|customer}}", label: "Last name" },
  { token: "{{company|your company}}", label: "Company" },
  { token: "{{email}}", label: "E-mail address" },
];

const newId = () => crypto.randomUUID().replaceAll("-", "").slice(0, 12);

const DEFAULTS: Record<MailBlockType, Omit<MailBlock, "id" | "type">> = {
  heading: { text: "", align: "left" },
  text: { html: "" },
  image: { alt: "", url: "", align: "center", size: 100 },
  imageText: { alt: "", html: "", side: "left" },
  button: { text: "", url: "", align: "left" },
  ticket: { text: "", align: "left", title: "", note: "" },
  divider: {},
  spacer: { size: 24 },
};

export function newBlock(type: MailBlockType, values: Partial<MailBlock> = {}): MailBlock {
  return { ...DEFAULTS[type], ...values, id: newId(), type };
}

export function insertAfter(blocks: MailBlock[], afterId: string | null, added: MailBlock[]): MailBlock[] {
  const at = blocks.findIndex((b) => b.id === afterId);
  return at < 0 ? [...blocks, ...added] : [...blocks.slice(0, at + 1), ...added, ...blocks.slice(at + 1)];
}

/// One line that tells blocks apart in the list.
export function blockSummary(b: MailBlock): string {
  if (b.type === "spacer") return `${b.size} px`;
  const words = b.text || new DOMParser().parseFromString((b.html ?? "").replaceAll("><", "> <"), "text/html").body.textContent || b.alt || "";
  return words.replace(/\s+/g, " ").trim();
}

/// What someone types → a complete link, or null when it can't be one.
export function completeLink(input: string): string | null {
  const value = input.trim();
  if (!value) return "";
  const withScheme = /^(https?:\/\/|mailto:|tel:)/i.test(value) ? value
    : /^[^\s@/]+@[^\s@/]+\.[^\s@/]+$/.test(value) ? `mailto:${value}`
      : /^[a-z][a-z0-9+.-]*:(?!\d)/i.test(value) ? null : `https://${value}`;
  if (!withScheme) return null;
  try {
    const url = new URL(withScheme);
    return url.protocol.startsWith("http") && !url.hostname.includes(".") ? null : withScheme;
  } catch {
    return null;
  }
}

export function copyName(name: string, taken: string[]): string {
  const used = new Set(taken.map((t) => t.toLowerCase()));
  for (let i = 1; ; i++) {
    const suffix = i === 1 ? " (copy)" : ` (copy ${i})`;
    const candidate = name.slice(0, 100 - suffix.length) + suffix;
    if (!used.has(candidate.toLowerCase())) return candidate;
  }
}

// ---- AI ---------------------------------------------------------------------

const KIND = { heading: "heading", text: "text", imageText: "text", button: "button", ticket: "button" } as const;

/// The texts the AI may work on. Links, images and layout stay out of it.
export function aiItems(design: MailDesign): MailAiItem[] {
  return design.blocks.flatMap((b) => {
    const kind = KIND[b.type as keyof typeof KIND];
    const text = kind === "text" ? b.html : b.text;
    return kind && text ? [{ id: b.id, kind, text }] : [];
  });
}

/// Puts accepted texts back in their own blocks.
export function applyAiTexts(content: MailContent, result: MailAiResult): MailContent {
  const byId = new Map(result.items.map((i) => [i.id, i]));
  return {
    ...content,
    subject: result.subject || content.subject,
    preheader: result.preheader || content.preheader,
    design: {
      ...content.design,
      blocks: content.design.blocks.map((b) => {
        const item = byId.get(b.id);
        if (!item) return b;
        return item.kind === "text" ? { ...b, html: item.text } : { ...b, text: item.text };
      }),
    },
  };
}

/// A newly written mail: its texts become new blocks.
export function applyAiMail(content: MailContent, result: MailAiResult, replace: boolean): MailContent {
  const added = result.items.map((i) => newBlock(i.kind, i.kind === "text" ? { html: i.text } : { text: i.text }));
  return {
    ...content,
    subject: replace || !content.subject ? result.subject : content.subject,
    preheader: replace || !content.preheader ? result.preheader : content.preheader,
    design: { ...content.design, blocks: replace ? added : [...content.design.blocks, ...added].slice(0, MAX_BLOCKS) },
  };
}

// ---- starting points --------------------------------------------------------

export interface Starter {
  id: string;
  title: string;
  hint: string;
  blocks: () => MailBlock[];
}

export const STARTERS: Starter[] = [
  { id: "blank", title: "Empty", hint: "Start from nothing", blocks: () => [newBlock("heading"), newBlock("text")] },
  {
    id: "newsletter", title: "Newsletter", hint: "Introduction, two items and a button",
    blocks: () => [
      newBlock("heading", { text: "Our news this month" }),
      newBlock("text", { html: "<p>Dear {{first_name|customer}},</p><p>Write a short introduction here.</p>" }),
      newBlock("divider"),
      newBlock("imageText", { html: "<p><strong>First item</strong></p><p>What is new, and why it matters to the reader.</p>" }),
      newBlock("imageText", { side: "right", html: "<p><strong>Second item</strong></p><p>What is new, and why it matters to the reader.</p>" }),
      newBlock("button", { text: "Read more", align: "center" }),
    ],
  },
  {
    id: "announcement", title: "Announcement", hint: "One message with one action",
    blocks: () => [
      newBlock("image"),
      newBlock("heading", { text: "What you announce" }),
      newBlock("text", { html: "<p>Dear {{first_name|customer}},</p><p>Say what changes, from when, and what the reader gets from it.</p>" }),
      newBlock("button", { text: "Discover more" }),
    ],
  },
  {
    id: "security", title: "Security notice", hint: "What happened and what to do now",
    blocks: () => [
      newBlock("heading", { text: "Important security notice" }),
      newBlock("text", { html: "<p>Dear {{first_name|customer}},</p><p>Say in one sentence what is wrong and who it affects.</p>" }),
      newBlock("heading", { text: "What you need to do" }),
      newBlock("text", { html: "<ol><li><p>First step</p></li><li><p>Second step</p></li></ol><p>Questions? Reply to this mail.</p>" }),
    ],
  },
];

export function newContent(starter: Starter): MailContent {
  return {
    subject: "", preheader: "", categoryId: null,
    design: { accentColor: "#007a87", backgroundColor: "#f2f4f5", blocks: starter.blocks() },
  };
}
