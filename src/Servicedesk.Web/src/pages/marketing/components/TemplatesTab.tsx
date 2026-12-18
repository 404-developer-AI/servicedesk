import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { formatDateTimeMedium } from "@/lib/dateFormat";
import { marketingApi, marketingKeys } from "@/lib/marketing-api";
import { marketingTemplateKeys, marketingTemplatesApi, type MailTemplateSummary } from "@/lib/marketing-templates-api";
import { cn } from "@/lib/utils";
import { STARTERS, copyName, newContent } from "../designer/design";
import { Field, ListPanel, TD, TH, TableHead } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

export function TemplatesTab() {
  const list = useQuery({ queryKey: marketingTemplateKeys.list(), queryFn: marketingTemplatesApi.list });
  const categories = useQuery({ queryKey: marketingKeys.categories(), queryFn: marketingApi.categories }).data ?? [];
  const [adding, setAdding] = React.useState(false);
  const templates = list.data ?? [];
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <Button size="sm" onClick={() => setAdding(true)}><Plus className="mr-1.5 h-4 w-4" /> New template</Button>
        <p className="text-xs text-muted-foreground">Design your mails here and send yourself a test.</p>
      </div>
      <ListPanel query={list} isEmpty={templates.length === 0} empty="No templates yet. Start with an empty mail or one of the examples.">
        <table className="w-full text-sm">
          <TableHead><th className={TH}>Template</th><th className={TH}>Category</th><th className={TH}>Last change</th><th className={TH} /></TableHead>
          <tbody className="divide-y divide-glass">
            {templates.map((t) => (
              <TemplateRow key={t.id} template={t} names={templates.map((x) => x.name)} category={categories.find((c) => c.id === t.categoryId)?.name} />
            ))}
          </tbody>
        </table>
      </ListPanel>
      {adding && <NewTemplateDialog onClose={() => setAdding(false)} />}
    </div>
  );
}

function TemplateRow({ template, names, category }: { template: MailTemplateSummary; names: string[]; category?: string }) {
  const confirm = useConfirm();
  const copy = useMarketingMutation(
    async () => marketingTemplatesApi.create(copyName(template.name, names), (await marketingTemplatesApi.get(template.id)).content),
    { success: "Template copied.", failure: "Could not copy the template." },
  );
  const remove = useMarketingMutation(() => marketingTemplatesApi.remove(template.id), { success: "Template deleted.", failure: "Could not delete the template." });
  return (
    <tr className="hover:bg-glass/60">
      <td className={TD}>
        <Link to="/marketing/templates/$templateId" params={{ templateId: template.id }} className="font-medium text-foreground hover:underline">{template.name}</Link>
        <div className="text-[11px] text-muted-foreground">{template.subject || "No subject yet"}</div>
      </td>
      <td className={`${TD} text-muted-foreground`}>{category ?? "—"}</td>
      <td className={`${TD} text-muted-foreground`}>
        {formatDateTimeMedium(template.updatedUtc)}
        {template.updatedBy && <div className="text-[11px]">{template.updatedBy}</div>}
      </td>
      <td className={`${TD} text-right`}>
        <Button size="sm" variant="ghost" disabled={copy.isPending} onClick={() => copy.mutate(undefined)}>Copy</Button>
        <Button size="sm" variant="ghost" disabled={remove.isPending} onClick={async () => {
          if (await confirm({ title: "Delete template", description: `Delete "${template.name}"? This can't be undone.`, tone: "destructive" })) remove.mutate(undefined);
        }}>Delete</Button>
      </td>
    </tr>
  );
}

function NewTemplateDialog({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate();
  const [name, setName] = React.useState("");
  const [starter, setStarter] = React.useState(STARTERS[0]);
  const config = useQuery({ queryKey: marketingKeys.config(), queryFn: marketingApi.config });
  const create = useMarketingMutation(() => marketingTemplatesApi.create(name.trim(), newContent(starter, config.data?.brand)), {
    failure: "Could not create the template.",
    onDone: ({ id }) => void navigate({ to: "/marketing/templates/$templateId", params: { templateId: id } }),
  });
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-w-lg">
        <DialogHeader>
          <DialogTitle>New template</DialogTitle>
          <DialogDescription>The name is only for you and your colleagues.</DialogDescription>
        </DialogHeader>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (name.trim() && !config.isPending && !create.isPending) create.mutate(undefined); }}>
          <Field label="Name" htmlFor="sd-mk-tpl-name"><Input id="sd-mk-tpl-name" autoFocus value={name} maxLength={100} onChange={(e) => setName(e.target.value)} /></Field>
          <div role="group" aria-label="Start with" className="grid grid-cols-2 gap-2">
            {STARTERS.map((s) => (
              <button key={s.id} type="button" aria-pressed={s === starter} onClick={() => setStarter(s)}
                className={cn("rounded-md border px-3 py-2 text-left text-sm transition-colors",
                  s === starter ? "border-primary/50 bg-primary/10 text-primary" : "border-glass-strong bg-glass text-foreground hover:bg-glass-hover")}>
                <span className="font-medium">{s.title}</span>
                <span className="block text-[11px] text-muted-foreground">{s.hint}</span>
              </button>
            ))}
          </div>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={!name.trim() || config.isPending || create.isPending}>Create and design</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
