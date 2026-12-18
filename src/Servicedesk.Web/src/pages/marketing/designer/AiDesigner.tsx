import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { Sparkles, Undo2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { DialogFooter } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { errorMessage } from "@/lib/http";
import type { MarketingBrand } from "@/lib/marketing-api";
import { marketingTemplatesApi, type MailContent } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";
import { imageIdsOf, type AiImage } from "./aiImage";
import { AiImages } from "./AiImages";
import { AiSourcePage } from "./AiSourcePage";
import { AI_TEXTAREA } from "./AiTexts";
import { aiItems, designBasis } from "./design";
import { CheckList, MailFrame } from "./MailPreview";
import { useMailPreview } from "./useMailPreview";

const nothing = () => undefined;

/// The AI designs a whole mail from a briefing, a web page and images. The
/// result is shown as the real mail and can be adjusted with more wishes.
export function AiDesigner({ content, brand, onAccept, onClose }: {
  content: MailContent;
  brand: MarketingBrand | undefined;
  onAccept: (next: MailContent) => void;
  onClose: () => void;
}) {
  const hasText = aiItems(content.design).length > 0;
  const [briefing, setBriefing] = React.useState("");
  const [language, setLanguage] = React.useState("");
  const [fromCurrent, setFromCurrent] = React.useState(false);
  const [pageUrl, setPageUrl] = React.useState("");
  const [pageBusy, setPageBusy] = React.useState(false);
  const [linkToPage, setLinkToPage] = React.useState(true);
  const [images, setImages] = React.useState<AiImage[]>([]);
  const [wish, setWish] = React.useState("");
  /// Every version so far; the last one is shown.
  const [versions, setVersions] = React.useState<MailContent[]>([]);
  const result = versions.at(-1);

  const design = useMutation({
    mutationFn: async (change: string) => {
      const imageIds = await imageIdsOf(images, setImages);
      return marketingTemplatesApi.aiDesign({
        briefing: briefing.trim(), wish: change, language: language.trim(), pageUrl, linkToPage, imageIds,
        current: change && result ? result : fromCurrent ? designBasis(content, brand) : null,
      });
    },
    onSuccess: (next, change) => {
      setVersions((old) => (change ? [...old, next] : [next]));
      setWish("");
    },
  });
  const ready = (briefing.trim().length > 0 || fromCurrent) && !pageBusy && !design.isPending;
  return (<>
    <div className="grid min-h-0 flex-1 gap-5 overflow-auto lg:grid-cols-[minmax(320px,400px)_1fr] lg:overflow-hidden">
      <div className="space-y-4 lg:overflow-auto lg:pr-2">
        <form id="sd-mk-ai-design" className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (ready) design.mutate(""); }}>
          <Field label={fromCurrent ? "What should the mail achieve? (optional)" : "What is the mail about?"} htmlFor="sd-mk-ai-briefing"
            hint="Give the facts and what the reader should do. The AI doesn't make them up.">
            <textarea id="sd-mk-ai-briefing" rows={6} maxLength={4000} value={briefing} onChange={(e) => setBriefing(e.target.value)} className={AI_TEXTAREA}
              placeholder="For example: we want to check the customer's network before the change. Ask for approval with a button." />
          </Field>
          <AiSourcePage linkToPage={linkToPage} onLinkToPage={setLinkToPage} onBusy={setPageBusy} onPage={(page) => {
            setPageUrl(page?.url ?? "");
            // Pictures of another page make no sense here; own images stay.
            setImages((old) => [...old.filter((i) => !i.fromPage),
              ...(page?.images ?? []).map((i, n) => ({ key: `page-${n}`, fromPage: true, selected: false, alt: i.alt, preview: i.dataUrl }))]);
          }} />
          <AiImages images={images} onChange={setImages} />
          <Field label="Language (optional)" htmlFor="sd-mk-ai-design-lang">
            <Input id="sd-mk-ai-design-lang" value={language} maxLength={40} placeholder="The language of your text" className="w-60" onChange={(e) => setLanguage(e.target.value)} />
          </Field>
          {hasText && (
            <label className="flex items-center gap-2 text-sm text-foreground">
              <input type="checkbox" checked={fromCurrent} onChange={(e) => setFromCurrent(e.target.checked)} /> Start from the mail I have now
            </label>
          )}
          <Button type="submit" variant={result ? "outline" : "default"} disabled={!ready}>
            <Sparkles className="mr-1.5 h-4 w-4" /> {design.isPending ? "Designing…" : result ? "Start over" : "Design the mail"}
          </Button>
        </form>
        {design.isError && <p role="alert" className="text-sm text-destructive">{errorMessage(design.error, "The AI could not help right now.")}</p>}
      </div>

      <section aria-label="Result" className="flex min-h-96 flex-col gap-3 lg:min-h-0">
        {result ? (<>
          <Result content={result} busy={design.isPending} />
          <form className="flex items-center gap-2" onSubmit={(e) => { e.preventDefault(); if (wish.trim() && !design.isPending) design.mutate(wish.trim()); }}>
            <Input value={wish} maxLength={1000} aria-label="What should be different?" placeholder="What should be different? For example: shorter, more colour, steps instead of text"
              disabled={design.isPending} onChange={(e) => setWish(e.target.value)} />
            <Button type="submit" variant="outline" disabled={!wish.trim() || design.isPending}>{design.isPending ? "Working…" : "Change it"}</Button>
            {versions.length > 1 && (
              <Button type="button" variant="ghost" disabled={design.isPending} onClick={() => setVersions((old) => old.slice(0, -1))}>
                <Undo2 className="mr-1.5 h-4 w-4" /> Undo
              </Button>
            )}
          </form>
        </>) : (
          <div className="flex flex-1 items-center justify-center rounded-md border border-dashed border-glass-strong p-8 text-center text-sm text-muted-foreground" aria-live="polite">
            {design.isPending ? "The AI is designing your mail. This can take a minute." : "Your mail appears here, exactly as it will be sent."}
          </div>
        )}
      </section>
    </div>
    <DialogFooter>
      <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
      <Button type="button" disabled={!result || design.isPending} onClick={() => result && onAccept({ ...result, categoryId: content.categoryId })}>
        {hasText ? "Replace my mail" : "Use this mail"}
      </Button>
    </DialogFooter>
  </>);
}

function Result({ content, busy }: { content: MailContent; busy: boolean }) {
  const preview = useMailPreview(content, false);
  // What is wrong with the settings is shown in the editor; here only what
  // belongs to this design counts.
  const checks = (preview.data?.checks ?? []).filter((c) => c.blockId);
  return (<>
    <div className="text-sm"><span className="text-muted-foreground">Subject: </span><span className="font-medium text-foreground">{preview.data?.subject || content.subject}</span></div>
    {preview.isError && <p className="text-xs text-destructive">{errorMessage(preview.error, "Could not show the mail.")}</p>}
    <div className={`flex min-h-0 flex-1 overflow-hidden rounded-md border border-glass transition-opacity ${busy ? "opacity-50" : ""}`}>
      <MailFrame html={preview.data?.html ?? ""} mobile={false} selectedId={null} onSelect={nothing} />
    </div>
    {checks.length > 0 && <div><p className="mb-1 text-xs text-muted-foreground">Still to do after you accept it:</p><CheckList checks={checks} onSelect={nothing} /></div>}
  </>);
}
