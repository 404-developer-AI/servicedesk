import { describe, expect, it } from "vitest";
import type { MailAiResult, MailContent } from "@/lib/marketing-templates-api";
import { aiItems, applyAiMail, applyAiTexts, blockSummary, completeLink, copyName, insertAfter, newBlock, newContent, STARTERS } from "./design";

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
    expect(next.design.blocks).toEqual([heading, { ...image, html: "<p>Better</p>" }, button]);
  });
  it("adds a written mail below, or replaces the mail", () => {
    const written = answer({ subject: "S", preheader: "P", items: [{ id: "n1", kind: "heading", text: "Hi" }, { id: "n2", kind: "text", text: "<p>x</p>" }] });
    const below = applyAiMail(content, written, false);
    expect(below.subject).toBe("Old");
    expect(below.design.blocks.map((b) => b.type)).toEqual(["heading", "imageText", "button", "heading", "text"]);
    const replaced = applyAiMail(content, written, true);
    expect(replaced).toMatchObject({ subject: "S", preheader: "P", categoryId: "c1" });
    expect(replaced.design.blocks).toHaveLength(2);
  });
});
