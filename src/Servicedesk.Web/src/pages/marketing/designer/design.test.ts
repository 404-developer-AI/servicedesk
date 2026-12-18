import { describe, expect, it } from "vitest";
import type { MailAiResult, MailContent } from "@/lib/marketing-templates-api";
import { toFile } from "./aiImage";
import { MAIL_ICONS } from "./mailIcons";
import { aiItems, applyAiTexts, blockSummary, completeLink, copyName, designBasis, insertAfter, newBlock, newContent, STARTERS } from "./design";

const heading = newBlock("heading", { text: "Title" });
const image = newBlock("imageText", { html: "<p>One</p><p>Two</p>", imageId: "i1", side: "right" });
const button = newBlock("button", { text: "Go", url: "https://example.com" });
const content: MailContent = {
  subject: "Old", preheader: "Pre", categoryId: "c1",
  design: { accentColor: "#000000", backgroundColor: "#ffffff", blocks: [heading, image, button] },
};
const answer = (patch: Partial<MailAiResult>): MailAiResult => ({ subject: "", preheader: "", items: [], subjects: [], ...patch });

describe("completeLink", () => {
  it.each([
    ["", ""],
    ["example.com/x", "https://example.com/x"],
    ["http://example.com", "http://example.com"],
    ["ann@example.com", "mailto:ann@example.com"],
    ["tel:+3211223344", "tel:+3211223344"],
    ["example.com:8443/x", "https://example.com:8443/x"],
    ["javascript:alert(1)", null],
    ["two words", null],
    ["localhost", null],
  ])("%s → %s", (input, expected) => expect(completeLink(input)).toBe(expected));
});

describe("blocks", () => {
  it("inserts after the selected block, or at the end", () => {
    const added = newBlock("divider");
    expect(insertAfter([heading, button], heading.id, [added])).toEqual([heading, added, button]);
    expect(insertAfter([heading, button], null, [added])).toEqual([heading, button, added]);
  });
  it("gives a copied block its own id", () => {
    const copy = newBlock("button", button);
    expect(copy).toMatchObject({ text: "Go", url: "https://example.com" });
    expect(copy.id).not.toBe(button.id);
  });
  it("summarises rich text without markup", () => expect(blockSummary(image)).toBe("One Two"));
  it("finds a free name for a copy", () => {
    expect(copyName("News", [])).toBe("News (copy)");
    expect(copyName("News", ["news (COPY)"])).toBe("News (copy 2)");
    expect(copyName("x".repeat(100), [])).toHaveLength(100);
  });
  it("builds every starting point with unique ids", () => {
    for (const s of STARTERS) {
      const ids = newContent(s).design.blocks.map((b) => b.id);
      expect(new Set(ids).size).toBe(ids.length);
    }
  });
});

describe("AI texts", () => {
  it("sends texts only, no links or images", () => {
    expect(aiItems(content.design)).toEqual([
      { id: heading.id, kind: "heading", text: "Title" },
      { id: image.id, kind: "text", text: "<p>One</p><p>Two</p>" },
      { id: button.id, kind: "button", text: "Go" },
    ]);
  });
  it("changes only the accepted texts and keeps everything else", () => {
    const next = applyAiTexts(content, answer({ subject: "New", items: [{ id: image.id, kind: "text", text: "<p>Better</p>" }] }));
    expect(next).toMatchObject({ subject: "New", preheader: "Pre", categoryId: "c1" });
    expect(next.design.blocks).toMatchObject([heading, { ...image, html: "<p>Better</p>" }, button]);
  });
  it("reaches every text of a block with parts", () => {
    const steps = newBlock("steps", { items: [{ icon: "check", title: "One", text: "First" }, { title: "Two" }] });
    const header = newBlock("header", { text: "Title", note: "Below", imageId: "logo" });
    const mail = { ...content, design: { ...content.design, blocks: [header, steps] } };
    expect(aiItems(mail.design).map((i) => i.text)).toEqual(["Title", "Below", "One", "First", "Two"]);
    const items = aiItems(mail.design).map((i) => ({ ...i, text: i.text.toUpperCase() }));
    const [h, s] = applyAiTexts(mail, answer({ items })).design.blocks;
    expect(h).toMatchObject({ text: "TITLE", note: "BELOW", imageId: "logo" });
    expect(s.items).toEqual([{ icon: "check", title: "ONE", text: "FIRST" }, { title: "TWO", text: undefined }]);
  });
});

describe("company look", () => {
  const brand = {
    logoImageId: "logo", logoOnDark: true, logoAlt: "Example", accentColor: "#00afff", darkColor: "#000028", textColor: "#0f0f0f", backgroundColor: "#ffffff",
  };
  it("starts a new mail with the logo and colours", () => {
    const { design } = newContent(STARTERS[1], brand);
    expect(design).toMatchObject({ accentColor: "#00afff", darkColor: "#000028", textColor: "#0f0f0f", backgroundColor: "#ffffff" });
    expect(design.blocks[0]).toMatchObject({ type: "header", imageId: "logo", variant: "inside", alt: "Example" });
  });
  it("leaves colours alone that someone chose", () => {
    expect(designBasis(newContent(STARTERS[0]), brand).design.accentColor).toBe("#00afff");
    expect(designBasis(content, brand).design.accentColor).toBe("#000000");
  });
});

describe("pictures of a web page", () => {
  it("become a file with a safe name", async () => {
    const file = toFile("data:image/jpeg;base64,AQID", "Our <team> / 2026");
    expect([file.name, file.type, file.size]).toEqual(["Our team  2026.jpg", "image/jpeg", 3]);
  });
});

it("offers 24 icons", () => expect(Object.keys(MAIL_ICONS)).toHaveLength(24));
