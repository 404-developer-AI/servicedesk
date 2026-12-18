import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { ExternalLink, Plus } from "lucide-react";
import { useConfirm } from "@/components/ConfirmDialog";
import { CopyButton } from "@/components/CopyButton";
import { Button } from "@/components/ui/button";
import { formatNumber } from "@/lib/format";
import { marketingApi, marketingKeys } from "@/lib/marketing-api";
import { marketingFormKeys, marketingFormsApi, type MarketingForm } from "@/lib/marketing-forms-api";
import { FormDialog } from "./FormDialog";
import { Notice } from "./MarketingNotices";
import { Chip, ListPanel, TD, TH, TableHead } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

/// Sign-up forms: a public page per form, to link to from a website or a mail.
/// `openId` opens one form (global search).
export function FormsTab({ openId, onOpened }: { openId: string | null; onOpened: () => void }) {
  const confirm = useConfirm();
  const list = useQuery({ queryKey: marketingFormKeys.list(), queryFn: marketingFormsApi.list });
  const categories = useQuery({ queryKey: marketingKeys.categories(), queryFn: marketingApi.categories }).data ?? [];
  const tags = useQuery({ queryKey: marketingKeys.tags(), queryFn: marketingApi.tags }).data ?? [];
  const [editing, setEditing] = React.useState<MarketingForm | null | undefined>(undefined);
  const remove = useMarketingMutation(marketingFormsApi.remove, { success: "Form deleted.", failure: "Could not delete the form." });
  const forms = React.useMemo(() => list.data?.items ?? [], [list.data]);

  React.useEffect(() => {
    if (!openId || !list.data) return;
    const wanted = forms.find((f) => f.id === openId);
    if (wanted) setEditing(wanted);
    onOpened();
  }, [openId, list.data, forms, onOpened]);

  const subscribesTo = (f: MarketingForm) =>
    [categories.find((c) => c.id === f.categoryId)?.name, ...tags.filter((t) => f.tagIds.includes(t.id)).map((t) => t.name)].filter(Boolean).join(", ");

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <Button size="sm" onClick={() => setEditing(null)}><Plus className="mr-1.5 h-4 w-4" /> New form</Button>
        <p className="text-xs text-muted-foreground">Link to the page from your website. An address joins the list after the visitor confirms by mail.</p>
      </div>
      {list.data?.senderError && <Notice tone="danger">Nobody can sign up yet. {list.data.senderError}</Notice>}
      <ListPanel query={list} isEmpty={forms.length === 0} empty="No forms yet. With a form, people put themselves on your list, and you have proof that they asked for it.">
        <table className="w-full text-sm">
          <TableHead>
            <th className={TH}>Form</th><th className={TH}>Page</th><th className={TH}>Category and tags</th>
            <th className={TH}>Confirmed</th><th className={TH}>Not confirmed yet</th><th className={TH} />
          </TableHead>
          <tbody className="divide-y divide-glass">
            {forms.map((f) => {
              const url = `${list.data?.baseUrl || window.location.origin}/subscribe/${f.id}`;
              return (
                <tr key={f.id} className="hover:bg-glass/60">
                  <td className={TD}>
                    <button type="button" onClick={() => setEditing(f)} className="text-left font-medium text-foreground hover:text-primary">{f.name}</button>
                    <div className="text-[11px] text-muted-foreground">{f.texts.title}</div>
                  </td>
                  <td className={TD}>
                    {f.isActive ? (
                      <div className="flex items-center gap-1">
                        <a href={url} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 text-primary hover:underline">Open <ExternalLink className="h-3.5 w-3.5" /></a>
                        <CopyButton value={url} label="Copy link" />
                      </div>
                    ) : <Chip>Closed</Chip>}
                  </td>
                  <td className={`${TD} text-muted-foreground`}>{subscribesTo(f)}</td>
                  <td className={`${TD} tabular-nums`}>{formatNumber(f.confirmed)}</td>
                  <td className={`${TD} tabular-nums`}>{formatNumber(f.waiting)}</td>
                  <td className={`${TD} text-right`}>
                    <Button size="sm" variant="ghost" onClick={() => setEditing(f)}>Edit</Button>
                    <Button size="sm" variant="ghost" disabled={remove.isPending} onClick={async () => {
                      if (await confirm({
                        title: "Delete form",
                        description: `Delete "${f.name}"? Its page and the confirmation links that are still open stop working. Who confirmed stays on the list.`,
                        confirmLabel: "Delete", tone: "destructive",
                      })) remove.mutate(f.id);
                    }}>Delete</Button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </ListPanel>
      {editing !== undefined && <FormDialog key={editing?.id ?? "new"} form={editing} categories={categories} tags={tags} onClose={() => setEditing(undefined)} />}
    </div>
  );
}
