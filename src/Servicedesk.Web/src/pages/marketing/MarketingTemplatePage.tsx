import * as React from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useBlocker, useNavigate, useParams } from "@tanstack/react-router";
import { ArrowLeft, Save, Send, ShieldAlert, Sparkles } from "lucide-react";
import { toast } from "sonner";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Skeleton } from "@/components/ui/skeleton";
import { ApiError, errorMessage } from "@/lib/http";
import { MARKETING_KEY, marketingApi, marketingKeys } from "@/lib/marketing-api";
import {
  marketingTemplateKeys, marketingTemplatesApi, type MailBlock, type MailContent, type MailTemplate,
} from "@/lib/marketing-templates-api";
import { Field } from "./components/shared";
import { AiDialog } from "./designer/AiDialog";
import { BlockList } from "./designer/BlockList";
import { CheckList, MailPreview } from "./designer/MailPreview";
import { TestMailDialog } from "./designer/TestMailDialog";
import { DEFAULT_COLORS, brandColors, copyName } from "./designer/design";
import { TokenField } from "./designer/fields";
import { useMailPreview } from "./designer/useMailPreview";

const NO_CATEGORY = "none";

export function MarketingTemplatePage() {
  const { templateId } = useParams({ strict: false }) as { templateId: string };
  const template = useQuery({
    queryKey: marketingTemplateKeys.detail(templateId),
    queryFn: () => marketingTemplatesApi.get(templateId),
    // A refresh in the background must not replace what is being edited.
    staleTime: Infinity, gcTime: 0, refetchOnWindowFocus: false,
  });
  if (template.isError) {
    return (
      <div className="space-y-3 p-2">
        <p className="text-sm text-destructive">{errorMessage(template.error, "Could not load this template.")}</p>
        <Link to="/marketing" search={{ tab: "templates" } as never} className="text-sm text-primary hover:underline">Back to the templates</Link>
      </div>
    );
  }
  if (!template.data) return <div className="space-y-3"><Skeleton className="h-10 w-80" /><Skeleton className="h-96 w-full" /></div>;
  return <Designer key={templateId} template={template.data} />;
}

type Draft = { name: string; content: MailContent };

function Designer({ template }: { template: MailTemplate }) {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const confirm = useConfirm();
  const [draft, setDraft] = React.useState<Draft>({ name: template.name, content: template.content });
  const [saved, setSaved] = React.useState(() => JSON.stringify(draft));
  const [version, setVersion] = React.useState(template.version);
  const [selectedId, setSelectedId] = React.useState<string | null>(null);
  const [withoutNames, setWithoutNames] = React.useState(false);
  const [dialog, setDialog] = React.useState<"ai" | "test" | null>(null);
  const { name, content } = draft;
  const dirty = JSON.stringify(draft) !== saved;

  const config = useQuery({ queryKey: marketingKeys.config(), queryFn: marketingApi.config });
  const categories = useQuery({ queryKey: marketingKeys.categories(), queryFn: marketingApi.categories }).data ?? [];
  const preview = useMailPreview(content, withoutNames);
  const checks = preview.data?.checks ?? [];
  const problemIds = new Set(checks.filter((c) => c.severity === "error" && c.blockId).map((c) => c.blockId!));
  const hasErrors = checks.some((c) => c.severity === "error");

  /// Set once the work is safe, so leaving does not ask.
  const leaving = React.useRef(false);
  useBlocker({
    shouldBlockFn: async () => dirty && !leaving.current && !(await confirm({
      title: "Leave without saving?", description: "Your changes to this template are lost.", confirmLabel: "Leave", tone: "destructive",
    })),
    enableBeforeUnload: () => dirty && !leaving.current,
  });

  const setContent = (patch: Partial<MailContent>) => setDraft((d) => ({ ...d, content: { ...d.content, ...patch } }));
  const setDesign = (patch: Partial<MailContent["design"]>) =>
    setDraft((d) => ({ ...d, content: { ...d.content, design: { ...d.content.design, ...patch } } }));
  const setBlocks = (update: (blocks: MailBlock[]) => MailBlock[]) =>
    setDraft((d) => ({ ...d, content: { ...d.content, design: { ...d.content.design, blocks: update(d.content.design.blocks) } } }));

  const copy = useMutation({
    mutationFn: async (d: Draft) => {
      const existing = await qc.fetchQuery({ queryKey: marketingTemplateKeys.list(), queryFn: marketingTemplatesApi.list, staleTime: 0 });
      return marketingTemplatesApi.create(copyName(d.name, existing.map((t) => t.name)), d.content);
    },
    onSuccess: ({ id }) => {
      leaving.current = true;
      void qc.invalidateQueries({ queryKey: MARKETING_KEY });
      toast.success("Saved as a copy.");
      void navigate({ to: "/marketing/templates/$templateId", params: { templateId: id } });
    },
    onError: (err) => toast.error(errorMessage(err, "Could not save a copy.")),
  });
  const save = useMutation({
    mutationFn: (d: Draft) => marketingTemplatesApi.update(template.id, version, d.name.trim(), d.content),
    onSuccess: (r, d) => {
      setVersion(r.version);
      setSaved(JSON.stringify(d));
      void qc.invalidateQueries({ queryKey: marketingTemplateKeys.list() });
      toast.success("Template saved.");
    },
    onError: async (err, d) => {
      if (err instanceof ApiError && (err.body as { code?: string } | null)?.code === "version_conflict") {
        if (await confirm({
          title: "Changed by someone else",
          description: "Someone saved this template while you were working on it. Save your version as a copy, so nothing is lost?",
          confirmLabel: "Save as copy",
        })) copy.mutate(d);
        return;
      }
      toast.error(errorMessage(err, "Could not save the template."));
    },
  });

  const applyAi = (next: MailContent) => {
    const before = content;
    setContent(next);
    // Only a person can choose where the answers go.
    const ticket = next.design.blocks.find((b) => b.type === "ticket" && !b.queueId);
    if (ticket) setSelectedId(ticket.id);
    toast.success(ticket ? "Mail updated. Choose the queue for the ticket button." : "Mail updated.",
      { action: { label: "Undo", onClick: () => setContent(before) } });
  };
  const category = categories.find((c) => c.id === content.categoryId);
  const brand = config.data?.brand;
  const house = brandColors(brand);
  const colors = { ...DEFAULT_COLORS, ...content.design };
  const inHouseStyle = (Object.keys(house) as (keyof typeof house)[]).every((k) => colors[k] === house[k]);
  const color = (key: keyof typeof house, label: string) => (
    <label className="flex items-center gap-2 text-xs font-medium text-muted-foreground">
      <input type="color" value={colors[key]} onChange={(e) => setDesign({ [key]: e.target.value })}
        className="h-8 w-10 cursor-pointer rounded-md border border-glass-strong bg-glass p-0.5" />
      {label}
    </label>
  );

  return (
    <div className="sd-marketing-designer flex min-h-0 w-full flex-1 flex-col gap-4" data-unsaved={dirty}>
      <header className="flex flex-wrap items-center gap-3">
        <Link to="/marketing" search={{ tab: "templates" } as never} aria-label="Back to the templates" className="rounded-md p-2 text-muted-foreground hover:bg-glass-hover hover:text-foreground">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <h1 className="sr-only">Mail template</h1>
        <Input value={name} maxLength={100} aria-label="Template name" className="w-72 font-medium"
          onChange={(e) => setDraft((d) => ({ ...d, name: e.target.value }))} />
        <span className="text-xs text-muted-foreground">{dirty ? "Unsaved changes" : "Saved"}</span>
        <div className="ml-auto flex flex-wrap gap-2">
          <Button variant="outline" disabled={!config.data?.aiReady} onClick={() => setDialog("ai")}
            title={config.data && !config.data.aiReady ? "AI is not set up. An administrator can do that under Settings → Integrations." : undefined}>
            <Sparkles className="mr-1.5 h-4 w-4" /> AI help
          </Button>
          <Button variant="outline" disabled={hasErrors || !preview.data} onClick={() => setDialog("test")}
            title={hasErrors ? "Fix the points marked in red first." : undefined}>
            <Send className="mr-1.5 h-4 w-4" /> Send test
          </Button>
          <Button disabled={!dirty || !name.trim() || save.isPending || copy.isPending} onClick={() => save.mutate(draft)}>
            <Save className="mr-1.5 h-4 w-4" /> {save.isPending ? "Saving…" : "Save"}
          </Button>
        </div>
      </header>

      <div className="grid min-h-0 flex-1 gap-4 lg:grid-cols-[minmax(340px,440px)_1fr]">
        <div className="min-h-0 space-y-4 overflow-auto pr-1">
          <div className="glass-panel space-y-3 p-4">
            <TokenField id="sd-mk-subject" label="Subject" value={content.subject} maxLength={200} onChange={(subject) => setContent({ subject })} />
            <TokenField id="sd-mk-preheader" label="Preview text" value={content.preheader} maxLength={200}
              placeholder="The line next to the subject in the inbox" onChange={(preheader) => setContent({ preheader })} />
            <Field label="Mail category">
              <Select value={content.categoryId ?? NO_CATEGORY} onValueChange={(v) => setContent({ categoryId: v === NO_CATEGORY ? null : v })}>
                <SelectTrigger aria-label="Mail category"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value={NO_CATEGORY}>Choose later</SelectItem>
                  {categories.filter((c) => c.isActive || c.id === content.categoryId).map((c) => (
                    <SelectItem key={c.id} value={c.id}>{c.name}{c.kind === "Service" ? " (service)" : ""}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </Field>
            {category?.kind === "Service" && (
              <p className="flex gap-2 rounded-md border border-destructive/30 bg-destructive/5 px-3 py-2 text-xs text-foreground">
                <ShieldAlert className="h-4 w-4 shrink-0 text-destructive" />
                Recipients can't unsubscribe from service mail. Don't sell or promote anything in it.
              </p>
            )}
            <div className="flex flex-wrap gap-4">
              {color("accentColor", "Accent")}{color("darkColor", "Dark areas")}{color("textColor", "Text")}{color("backgroundColor", "Around the mail")}
            </div>
            {brand && !inHouseStyle && <Button type="button" size="sm" variant="ghost" onClick={() => setDesign(house)}>Use the company colours</Button>}
          </div>
          <BlockList blocks={content.design.blocks} brand={brand} selectedId={selectedId} problemIds={problemIds} onSelect={setSelectedId} onChange={setBlocks} />
        </div>
        <div className="flex min-h-0 flex-col gap-3">
          <MailPreview data={preview.data} error={preview.error} withoutNames={withoutNames} onWithoutNames={setWithoutNames}
            selectedId={selectedId} onSelect={setSelectedId} />
          {preview.data && <div className="glass-panel p-3"><CheckList checks={checks} onSelect={setSelectedId} /></div>}
        </div>
      </div>

      {dialog === "ai" && <AiDialog content={content} brand={brand} onApply={applyAi} onClose={() => setDialog(null)} />}
      {dialog === "test" && <TestMailDialog content={content} onClose={() => setDialog(null)} />}
    </div>
  );
}
