import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { toast } from "sonner";
import { SafeHtml } from "@/components/SafeHtml";
import { Button } from "@/components/ui/button";
import { DialogFooter } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { errorMessage } from "@/lib/http";
import { marketingTemplatesApi, type MailAiResult, type MailAiTask, type MailContent } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";
import { aiItems, applyAiTexts } from "./design";

export const AI_TEXTAREA = "w-full rounded-md border border-glass bg-glass px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground/60 focus:outline-hidden focus:ring-1 focus:ring-ring";

type Row = { key: string; label: string; before: string; after: string; html: boolean };

function rowsOf(content: MailContent, result: MailAiResult): Row[] {
  const current = new Map(aiItems(content.design).map((i) => [i.id, i.text]));
  return [
    { key: "subject", label: "Subject", before: content.subject, after: result.subject, html: false },
    { key: "preheader", label: "Preview text", before: content.preheader, after: result.preheader, html: false },
    ...result.items.map((i) => ({
      key: i.id, label: i.kind === "heading" ? "Short text" : i.kind === "button" ? "Button" : "Text",
      before: current.get(i.id) ?? "", after: i.text, html: i.kind === "text",
    })),
  ].filter((r) => r.after && r.after !== r.before);
}

/// AI work on the texts of the mail; its layout stays as it is.
export function AiTexts({ task, content, onAccept, onClose }: {
  task: MailAiTask;
  content: MailContent;
  onAccept: (next: MailContent) => void;
  onClose: () => void;
}) {
  const hasText = aiItems(content.design).length > 0;
  const [instruction, setInstruction] = React.useState("");
  const [language, setLanguage] = React.useState("");
  const [skipped, setSkipped] = React.useState<Set<string>>(new Set());
  const ask = useMutation({
    mutationFn: () => marketingTemplatesApi.ai({
      task, instruction: instruction.trim(), language: language.trim(),
      subject: content.subject, preheader: content.preheader, items: aiItems(content.design),
    }),
    onMutate: () => setSkipped(new Set()),
    onError: (err) => toast.error(errorMessage(err, "The AI could not help right now.")),
  });
  const result = ask.data;
  const rows = result ? rowsOf(content, result) : [];
  const ready = hasText && (task !== "translate" || language.trim().length > 0);
  const acceptTexts = () => {
    if (!result) return;
    onAccept(applyAiTexts(content, {
      ...result,
      subject: skipped.has("subject") ? "" : result.subject,
      preheader: skipped.has("preheader") ? "" : result.preheader,
      items: result.items.filter((i) => !skipped.has(i.id)),
    }));
  };
  return (<>
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (ready && !ask.isPending) ask.mutate(); }}>
      {!hasText && <p className="text-xs text-muted-foreground">This mail has no text yet. Let the AI design one, or add a text block first.</p>}
      <Field label="Anything to keep in mind? (optional)" htmlFor="sd-mk-ai-text">
        <textarea id="sd-mk-ai-text" rows={2} maxLength={4000} value={instruction} onChange={(e) => setInstruction(e.target.value)} className={AI_TEXTAREA} />
      </Field>
      <div className="flex items-end gap-3">
        <Field label={task === "translate" ? "Translate to" : "Language (optional)"} htmlFor="sd-mk-ai-lang">
          <Input id="sd-mk-ai-lang" value={language} maxLength={40} placeholder="e.g. Dutch" className="w-48" onChange={(e) => setLanguage(e.target.value)} />
        </Field>
        <Button type="submit" variant={result ? "outline" : "default"} disabled={!ready || ask.isPending}>
          {ask.isPending ? "Working…" : result ? "Try again" : "Ask the AI"}
        </Button>
      </div>
    </form>

    {result && !ask.isPending && (
      <div className="min-h-0 flex-1 space-y-2 overflow-auto border-t border-glass pt-3" aria-live="polite">
        {task === "subjects" ? result.subjects.map((s) => (
          <button key={s} type="button" onClick={() => onAccept({ ...content, subject: s })}
            className="block w-full rounded-md border border-glass-strong bg-glass px-3 py-2 text-left text-sm text-foreground hover:bg-glass-hover">{s}</button>
        )) : rows.length === 0 ? <p className="text-sm text-muted-foreground">The AI has nothing to change.</p>
          : rows.map((r) => (
            <label key={r.key} className="flex gap-3 rounded-md border border-glass-strong bg-glass px-3 py-2 text-sm">
              <input type="checkbox" className="mt-1" aria-label={`Use the new ${r.label.toLowerCase()}`} checked={!skipped.has(r.key)}
                onChange={() => setSkipped((old) => { const next = new Set(old); if (!next.delete(r.key)) next.add(r.key); return next; })} />
              <div className="min-w-0 flex-1 space-y-1.5">
                <div className="text-[11px] font-medium text-muted-foreground">{r.label}</div>
                {r.before && <TextOrHtml html={r.html} value={r.before} className="text-xs text-muted-foreground line-through decoration-muted-foreground/40" />}
                <TextOrHtml html={r.html} value={r.after} className="text-sm text-foreground" />
              </div>
            </label>
          ))}
      </div>
    )}

    <DialogFooter>
      <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
      {result && task !== "subjects" && rows.length > 0 && (
        <Button type="button" disabled={rows.every((r) => skipped.has(r.key))} onClick={acceptTexts}>Use selected texts</Button>
      )}
    </DialogFooter>
  </>);
}

function TextOrHtml({ html, value, className }: { html: boolean; value: string; className: string }) {
  return html ? <div className="pointer-events-none"><SafeHtml html={value} className={className} /></div> : <p className={className}>{value}</p>;
}
