import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { FileText } from "lucide-react";
import { errorMessage } from "@/lib/http";
import { marketingTemplatesApi, type MailSourcePage } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";
import { LinkField } from "./fields";

/// The one web page the AI may use. It is read as soon as the field is left,
/// so the user sees that it is the right page before asking for a mail.
export function AiSourcePage({ linkToPage, onLinkToPage, onPage, onBusy }: {
  linkToPage: boolean;
  onLinkToPage: (v: boolean) => void;
  /** null = no page, or it could not be read. */
  onPage: (page: MailSourcePage | null) => void;
  onBusy: (busy: boolean) => void;
}) {
  /// The last address asked for: a slow answer for an older one is dropped.
  const wanted = React.useRef("");
  const read = useMutation({
    mutationFn: marketingTemplatesApi.aiPage,
    onSuccess: (page, url) => { if (wanted.current === url) onPage(page); },
    onSettled: (_page, _err, url) => { if (wanted.current === url) onBusy(false); },
  });
  const change = (url: string) => {
    if (url === wanted.current) return;
    wanted.current = url;
    onPage(null);
    onBusy(url !== "");
    if (url) read.mutate(url);
    else read.reset();
  };
  return (
    <div className="space-y-2">
      <Field label="Web page as source (optional)" htmlFor="sd-mk-ai-url"
        hint="The AI uses only this page for background, nothing else on the web. Links in the text above are not opened.">
        <LinkField id="sd-mk-ai-url" value="" onChange={change} />
      </Field>
      <div aria-live="polite">
        {read.isPending && <p className="text-xs text-muted-foreground">Reading the page…</p>}
        {read.isError && <p className="text-xs text-destructive">{errorMessage(read.error, "This page could not be read.")} You can go on without it.</p>}
        {read.data && (
          <div className="flex gap-2 rounded-md border border-glass-strong bg-glass px-3 py-2">
            <FileText className="mt-0.5 h-4 w-4 shrink-0 text-primary" />
            <div className="min-w-0">
              <p className="text-sm font-medium text-foreground">{read.data.title}</p>
              {read.data.description && <p className="line-clamp-2 text-xs text-muted-foreground">{read.data.description}</p>}
            </div>
          </div>
        )}
      </div>
      {read.data && (
        <label className="flex items-center gap-2 text-sm text-foreground">
          <input type="checkbox" checked={linkToPage} onChange={(e) => onLinkToPage(e.target.checked)} /> Put a link to this page in the mail for more information
        </label>
      )}
    </div>
  );
}
