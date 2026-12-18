import * as React from "react";
import { EditorContent, useEditor } from "@tiptap/react";
import StarterKit from "@tiptap/starter-kit";
import Link from "@tiptap/extension-link";
import { Bold, Italic, Link as LinkIcon, List, ListOrdered, Underline } from "lucide-react";
import { ToolbarButton, ToolbarSeparator } from "@/components/EditorToolbarButton";
import { TokenVariableMenu } from "@/components/TokenVariableMenu";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { completeLink, MAIL_TOKENS } from "./design";

const TOKEN_TITLE = "Insert a detail of the recipient. The word after | is used when it is empty.";

/// One line of text that may contain placeholders.
export function TokenField({ id, value, onChange, maxLength, placeholder, label }: {
  id: string;
  value: string;
  onChange: (value: string) => void;
  maxLength: number;
  placeholder?: string;
  label: string;
}) {
  const ref = React.useRef<HTMLInputElement>(null);
  const insert = (token: string) => {
    const el = ref.current;
    const start = el?.selectionStart ?? value.length;
    const next = value.slice(0, start) + token + value.slice(el?.selectionEnd ?? start);
    if (next.length <= maxLength) onChange(next);
  };
  return (
    <div className="space-y-1.5">
      <div className="flex items-center justify-between gap-2">
        <label htmlFor={id} className="text-xs font-medium text-muted-foreground">{label}</label>
        <TokenVariableMenu tokens={MAIL_TOKENS} onPick={insert} title={TOKEN_TITLE} />
      </div>
      <Input ref={ref} id={id} value={value} maxLength={maxLength} placeholder={placeholder} onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}

/// A link, completed when the field is left: "example.com" → "https://…".
export function LinkField({ id, value, onChange }: { id: string; value: string; onChange: (url: string) => void }) {
  const [draft, setDraft] = React.useState(value);
  const [invalid, setInvalid] = React.useState(false);
  const commit = () => {
    const link = completeLink(draft);
    setInvalid(link === null);
    if (link !== null) setDraft(link);
    onChange(link ?? "");
  };
  return (
    <>
      <Input id={id} value={draft} maxLength={2000} placeholder="https://example.com" aria-invalid={invalid}
        onChange={(e) => setDraft(e.target.value)} onBlur={commit} />
      {invalid && <p className="text-[11px] text-destructive">This is not a complete link, so it is not used.</p>}
    </>
  );
}

/// Rich text with only what survives in every mail program.
export function MailTextEditor({ value, onChange, label }: { value: string; onChange: (html: string) => void; label: string }) {
  const [link, setLink] = React.useState<string | null>(null);
  const [badLink, setBadLink] = React.useState(false);
  const editor = useEditor({
    extensions: [
      StarterKit.configure({ link: false, heading: false, blockquote: false, code: false, codeBlock: false, horizontalRule: false, strike: false }),
      Link.configure({ autolink: true, openOnClick: false, protocols: ["mailto", "tel"] }),
    ],
    content: value,
    editorProps: { attributes: { "aria-label": label } },
    onUpdate: ({ editor: e }) => onChange(e.isEmpty ? "" : e.getHTML()),
  });

  // A text that comes from elsewhere (AI, undo), never while typing.
  React.useEffect(() => {
    if (!editor || editor.isDestroyed || editor.isFocused) return;
    if ((editor.isEmpty ? "" : editor.getHTML()) !== value) editor.commands.setContent(value, { emitUpdate: false });
  }, [editor, value]);

  if (!editor) return null;
  const run = () => editor.chain().focus();
  const applyLink = () => {
    const href = completeLink(link ?? "");
    setBadLink(href === null);
    if (href === null) return;
    const chain = run().extendMarkRange("link");
    if (!href) chain.unsetLink().run();
    else if (editor.state.selection.empty && !editor.isActive("link")) run().insertContent({ type: "text", text: href, marks: [{ type: "link", attrs: { href } }] }).run();
    else chain.setLink({ href }).run();
    setLink(null);
  };
  return (
    <div className="overflow-hidden rounded-md border border-glass bg-glass">
      <div className="flex flex-wrap items-center gap-1 border-b border-glass px-2 py-1.5">
        <ToolbarButton title="Bold" active={editor.isActive("bold")} onClick={() => run().toggleBold().run()}><Bold size={13} /></ToolbarButton>
        <ToolbarButton title="Italic" active={editor.isActive("italic")} onClick={() => run().toggleItalic().run()}><Italic size={13} /></ToolbarButton>
        <ToolbarButton title="Underline" active={editor.isActive("underline")} onClick={() => run().toggleUnderline().run()}><Underline size={13} /></ToolbarButton>
        <ToolbarSeparator />
        <ToolbarButton title="Bullet list" active={editor.isActive("bulletList")} onClick={() => run().toggleBulletList().run()}><List size={13} /></ToolbarButton>
        <ToolbarButton title="Numbered list" active={editor.isActive("orderedList")} onClick={() => run().toggleOrderedList().run()}><ListOrdered size={13} /></ToolbarButton>
        <ToolbarButton title="Link" active={editor.isActive("link")}
          onClick={() => { setBadLink(false); setLink((editor.getAttributes("link").href as string | undefined) ?? ""); }}><LinkIcon size={13} /></ToolbarButton>
        <div className="ml-auto">
          <TokenVariableMenu tokens={MAIL_TOKENS} title={TOKEN_TITLE} onPick={(t) => run().insertContent(t).run()} />
        </div>
      </div>
      {link !== null && (
        <form className="flex items-center gap-2 border-b border-glass px-2 py-1.5" onSubmit={(e) => { e.preventDefault(); applyLink(); }}>
          <Input autoFocus value={link} aria-label="Link" aria-invalid={badLink} placeholder="https://example.com (empty removes the link)" className="h-8 text-xs"
            onChange={(e) => setLink(e.target.value)} onKeyDown={(e) => { if (e.key === "Escape") setLink(null); }} />
          <Button type="submit" size="sm">Apply</Button>
          <Button type="button" size="sm" variant="ghost" onClick={() => setLink(null)}>Cancel</Button>
        </form>
      )}
      <EditorContent editor={editor} className="rte-content rich-prose px-3 py-2.5 text-sm" style={{ "--rte-min-height": "90px" } as React.CSSProperties} />
    </div>
  );
}
