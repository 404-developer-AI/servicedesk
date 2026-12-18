import * as React from "react";
import { CheckCircle2, CircleAlert, Monitor, Smartphone, TriangleAlert } from "lucide-react";
import { errorMessage } from "@/lib/http";
import { cn } from "@/lib/utils";
import type { MailCheck, MailPreviewResult } from "@/lib/marketing-templates-api";
import { Choice } from "./BlockFields";

type Mode = "desktop" | "mobile" | "text";

/// The mail exactly as the server will send it, with what still needs work.
export function MailPreview({ data, error, withoutNames, onWithoutNames, selectedId, onSelect }: {
  data: MailPreviewResult | undefined;
  error: unknown;
  withoutNames: boolean;
  onWithoutNames: (v: boolean) => void;
  selectedId: string | null;
  onSelect: (blockId: string) => void;
}) {
  const [mode, setMode] = React.useState<Mode>("desktop");
  return (
    <section aria-label="Preview" className="glass-panel flex min-h-0 flex-1 flex-col overflow-hidden">
      <div className="flex flex-wrap items-center gap-3 border-b border-glass px-3 py-2">
        <Choice label="Show as" hideLabel value={mode} onChange={setMode} options={[
          { value: "desktop", label: "Computer", icon: Monitor },
          { value: "mobile", label: "Phone", icon: Smartphone },
          { value: "text", label: "Plain text" },
        ]} />
        <Choice label="Recipient" value={withoutNames ? "none" : "sample"} onChange={(v) => onWithoutNames(v === "none")}
          options={[{ value: "sample", label: "Ann Example" }, { value: "none", label: "No name known" }]} />
      </div>
      <div className="border-b border-glass px-4 py-2 text-sm">
        <span className="text-muted-foreground">Subject: </span>
        <span className="font-medium text-foreground">{data?.subject || "—"}</span>
      </div>
      {error ? <p className="border-b border-glass px-4 py-2 text-xs text-destructive">{errorMessage(error, "Could not update the preview.")}</p> : null}
      {mode === "text"
        ? <pre className="min-h-80 flex-1 overflow-auto whitespace-pre-wrap p-4 font-sans text-sm text-foreground">{data?.text}</pre>
        : <MailFrame html={data?.html ?? ""} mobile={mode === "mobile"} selectedId={selectedId} onSelect={onSelect} />}
    </section>
  );
}

/// No scripts run in the frame (sandbox); same-origin only lets this page
/// find the clicked block and keep the scroll position.
export function MailFrame({ html, mobile, selectedId, onSelect }: {
  html: string; mobile: boolean; selectedId: string | null; onSelect: (blockId: string) => void;
}) {
  const ref = React.useRef<HTMLIFrameElement>(null);
  const scroll = React.useRef(0);
  const select = React.useRef(onSelect);
  React.useEffect(() => { select.current = onSelect; });

  const mark = React.useCallback(() => {
    ref.current?.contentDocument?.querySelectorAll<HTMLElement>("[data-block]").forEach((el) => {
      el.style.cursor = "pointer";
      el.style.outline = el.dataset.block === selectedId ? "2px solid #007a87" : "";
    });
  }, [selectedId]);
  React.useEffect(() => {
    mark();
    if (selectedId) ref.current?.contentDocument?.querySelector(`[data-block="${selectedId}"]`)?.scrollIntoView({ block: "nearest" });
  }, [mark, selectedId]);

  const onLoad = () => {
    const frame = ref.current?.contentWindow;
    if (!frame) return;
    frame.scrollTo(0, scroll.current);
    frame.addEventListener("scroll", () => { scroll.current = frame.scrollY; });
    frame.document.addEventListener("click", (e) => {
      e.preventDefault(); // links in a preview go nowhere
      const block = (e.target as Element).closest?.<HTMLElement>("[data-block]")?.dataset.block;
      if (block) select.current(block);
    });
    mark();
  };
  return (
    <div className="flex min-h-80 flex-1 justify-center bg-glass">
      <iframe ref={ref} title="Preview of the mail" srcDoc={html} sandbox="allow-same-origin" onLoad={onLoad}
        className={cn("h-full border-0 bg-white", mobile ? "w-[375px]" : "w-full")} />
    </div>
  );
}

export function CheckList({ checks, onSelect }: { checks: MailCheck[]; onSelect: (blockId: string) => void }) {
  if (checks.length === 0)
    return <p className="flex items-center gap-2 text-xs text-muted-foreground"><CheckCircle2 className="h-4 w-4 text-primary" /> Ready to send.</p>;
  return (
    <ul className="max-h-40 space-y-1.5 overflow-auto text-xs" aria-label="Checks">
      {checks.map((c, i) => {
        const Icon = c.severity === "error" ? CircleAlert : TriangleAlert;
        return (
          <li key={i} className="flex gap-2">
            <Icon aria-label={c.severity === "error" ? "Must be fixed" : "Advice"}
              className={cn("mt-px h-3.5 w-3.5 shrink-0", c.severity === "error" ? "text-destructive" : "text-muted-foreground")} />
            {c.blockId
              ? <button type="button" className="text-left text-foreground underline-offset-2 hover:underline" onClick={() => onSelect(c.blockId!)}>{c.message}</button>
              : <span className="text-foreground">{c.message}</span>}
          </li>
        );
      })}
    </ul>
  );
}
