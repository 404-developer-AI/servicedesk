import type { MarketingBrand } from "@/lib/marketing-api";
import type {
  MailAiItem, MailAiResult, MailBlock, MailBlockType, MailContent, MailDesign,
} from "@/lib/marketing-templates-api";

/// Pure helpers of the mail designer: blocks, starting points and the merge
/// of an AI answer.

export const BLOCK_LABELS: Record<MailBlockType, string> = {
  header: "Header",
  heading: "Heading",
  text: "Text",
  callout: "Highlighted message",
  facts: "Key facts",
  steps: "Steps",
  columns: "Columns",
  image: "Image",
  imageText: "Image with text",
  button: "Button",
  ticket: "Ticket button",
  divider: "Line",
  spacer: "Space",
};

export const MAX_BLOCKS = 60;
export const MAX_ITEMS: Partial<Record<MailBlockType, number>> = { facts: 4, steps: 8, columns: 3 };

/// The part after | is used for addresses where the field is empty.
export const MAIL_TOKENS = [
  { token: "{{first_name|customer}}", label: "First name" },
  { token: "{{last_name|customer}}", label: "Last name" },
  { token: "{{company|your company}}", label: "Company" },
  { token: "{{email}}", label: "E-mail address" },
];

const newId = () => crypto.randomUUID().replaceAll("-", "").slice(0, 12);

const DEFAULTS: Record<MailBlockType, Omit<MailBlock, "id" | "type">> = {
  header: { text: "", note: "", alt: "", align: "left", size: 180 },
  heading: { text: "", align: "left" },
  text: { html: "" },
  callout: { text: "", html: "" },
  facts: { items: [{}, {}] },
  steps: { items: [{}, {}, {}] },
  columns: { items: [{}, {}] },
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

/// A header with the company logo.
export function newHeader(brand: MarketingBrand | undefined, values: Partial<MailBlock> = {}): MailBlock {
  const logo: Partial<MailBlock> = brand?.logoImageId
    ? { imageId: brand.logoImageId, alt: brand.logoAlt, ...(brand.logoOnDark ? { variant: "inside" as const } : {}) } : {};
  return newBlock("header", { ...logo, ...values });
}

type Colors = Omit<MailDesign, "blocks">;

export const DEFAULT_COLORS: Required<Colors> = { accentColor: "#007a87", darkColor: "#1f2933", textColor: "#1f2933", backgroundColor: "#f2f4f5" };

export function brandColors(brand: MarketingBrand | undefined): Required<Colors> {
  return brand
    ? { accentColor: brand.accentColor, darkColor: brand.darkColor, textColor: brand.textColor, backgroundColor: brand.backgroundColor }
    : DEFAULT_COLORS;
}

export function insertAfter(blocks: MailBlock[], afterId: string | null, added: MailBlock[]): MailBlock[] {
  const at = blocks.findIndex((b) => b.id === afterId);
  return at < 0 ? [...blocks, ...added] : [...blocks.slice(0, at + 1), ...added, ...blocks.slice(at + 1)];
}

/// One line that tells blocks apart in the list.
export function blockSummary(b: MailBlock): string {
  if (b.type === "spacer") return `${b.size} px`;
  if (b.items) return b.items.map((i) => i.title || i.text).filter(Boolean).join(" · ");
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

/// Every text in a block the AI may work on. A part of a block that holds
/// several has its own id: "<block>:<field>" or "<block>:<item>:<field>".
function textsOf(b: MailBlock): MailAiItem[] {
  const line = (field: "text" | "note", kind: MailAiItem["kind"], id = `${b.id}:${field}`): MailAiItem => ({ id, kind, text: b[field] ?? "" });
  const html: MailAiItem = { id: b.id, kind: "text", text: b.html ?? "" };
  switch (b.type) {
    case "heading": return [line("text", "heading", b.id)];
    case "button": case "ticket": return [line("text", "button", b.id)];
    case "text": case "imageText": return [html];
    case "header": return [line("text", "heading"), line("note", "heading")];
    case "callout": return [line("text", "heading"), html];
    default: return (b.items ?? []).flatMap((item, i) => (["title", "text"] as const)
      .map((field) => ({ id: `${b.id}:${i}:${field}`, kind: "heading" as const, text: item[field] ?? "" })));
  }
}

/// The texts of the mail. Links, images and layout stay out of it.
export function aiItems(design: MailDesign): MailAiItem[] {
  return design.blocks.flatMap(textsOf).filter((i) => i.text);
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
        const next = { ...b };
        const own = byId.get(b.id);
        if (own) next[own.kind === "text" ? "html" : "text"] = own.text;
        for (const field of ["text", "note"] as const) next[field] = byId.get(`${b.id}:${field}`)?.text ?? next[field];
        if (b.items) next.items = b.items.map((item, i) => ({
          ...item,
          title: byId.get(`${b.id}:${i}:title`)?.text ?? item.title,
          text: byId.get(`${b.id}:${i}:text`)?.text ?? item.text,
        }));
        return next;
      }),
    },
  };
}

/// The mail the AI designs from. Colours nobody chose yet give way to the
/// company colours.
export function designBasis(content: MailContent, brand: MarketingBrand | undefined): MailContent {
  const untouched = content.design.accentColor === DEFAULT_COLORS.accentColor;
  return untouched ? { ...content, design: { ...content.design, ...brandColors(brand) } } : content;
}

// ---- starting points --------------------------------------------------------

export interface Starter {
  id: string;
  title: string;
  hint: string;
  /// The header is added to these.
  heading: string;
  blocks: () => MailBlock[];
}

export const STARTERS: Starter[] = [
  { id: "blank", title: "Empty", hint: "Start from nothing", heading: "", blocks: () => [newBlock("text")] },
  {
    id: "newsletter", title: "Newsletter", hint: "Introduction, two items and a button", heading: "Our news this month",
    blocks: () => [
      newBlock("text", { html: "<p>Dear {{first_name|customer}},</p><p>Write a short introduction here.</p>" }),
      newBlock("divider"),
      newBlock("imageText", { html: "<p><strong>First item</strong></p><p>What is new, and why it matters to the reader.</p>" }),
      newBlock("imageText", { side: "right", html: "<p><strong>Second item</strong></p><p>What is new, and why it matters to the reader.</p>" }),
      newBlock("button", { text: "Read more", align: "center" }),
    ],
  },
  {
    id: "announcement", title: "Announcement", hint: "One message with one action", heading: "What you announce",
    blocks: () => [
      newBlock("image"),
      newBlock("text", { html: "<p>Dear {{first_name|customer}},</p><p>Say what changes, from when, and what the reader gets from it.</p>" }),
      newBlock("facts", { items: [{ title: "1 March", text: "Starts on" }, { title: "Free", text: "For customers" }] }),
      newBlock("button", { text: "Discover more" }),
    ],
  },
  {
    id: "security", title: "Security notice", hint: "What happened and what to do now", heading: "Important security notice",
    blocks: () => [
      newBlock("text", { html: "<p>Dear {{first_name|customer}},</p><p>Say in one sentence what is wrong and who it affects.</p>" }),
      newBlock("callout", { text: "Who is affected", html: "<p>Say who has to act, and before when.</p>" }),
      newBlock("heading", { text: "What you need to do", variant: "accent" }),
      newBlock("steps", { items: [{ title: "First step", text: "What to do." }, { title: "Second step", text: "What to do next." }] }),
      newBlock("text", { html: "<p>Questions? Reply to this mail.</p>" }),
    ],
  },
];

export function newContent(starter: Starter, brand?: MarketingBrand): MailContent {
  return {
    subject: "", preheader: "", categoryId: null,
    design: { ...brandColors(brand), blocks: [newHeader(brand, { text: starter.heading }), ...starter.blocks()] },
  };
}
