import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Plus } from "lucide-react";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { useDebounced } from "@/hooks/useDebounced";
import { formatNumber } from "@/lib/format";
import { marketingApi, marketingKeys, type MarketingSegment, type MarketingTag, type TagRules } from "@/lib/marketing-api";
import { Field, ListPanel, TD, TH, TableHead, TagPicker } from "./shared";
import { describeRules } from "./segmentRules";
import { useMarketingMutation } from "./useMarketingMutation";

/// Segments: saved groups based on tags. They follow the tags, so an address
/// that gets the tag later joins by itself.
export function SegmentsTab({ onShowAddresses }: { onShowAddresses: (id: string) => void }) {
  const confirm = useConfirm();
  const list = useQuery({ queryKey: marketingKeys.segments(), queryFn: marketingApi.segments });
  const tags = useQuery({ queryKey: marketingKeys.tags(), queryFn: marketingApi.tags }).data ?? [];
  const [editing, setEditing] = React.useState<MarketingSegment | null | undefined>(undefined);
  const remove = useMarketingMutation(marketingApi.deleteSegment, { success: "Segment deleted.", failure: "Could not delete the segment." });
  const segments = list.data ?? [];

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div><Button size="sm" onClick={() => setEditing(null)}><Plus className="mr-1.5 h-4 w-4" /> New segment</Button></div>
      <ListPanel query={list} isEmpty={segments.length === 0}
        empty="No segments yet. A segment is a saved group, for example everyone tagged firewall but not school.">
        <table className="w-full text-sm">
          <TableHead>
            <th className={TH}>Segment</th><th className={TH}>Rules</th><th className={TH}>Addresses</th><th className={TH} />
          </TableHead>
          <tbody className="divide-y divide-glass">
            {segments.map((s) => (
              <tr key={s.id} className="hover:bg-glass/60">
                <td className={TD}>
                  <button type="button" onClick={() => setEditing(s)} className="text-left font-medium text-foreground hover:text-primary">{s.name}</button>
                  {s.description && <div className="text-[11px] text-muted-foreground">{s.description}</div>}
                </td>
                <td className={`${TD} text-muted-foreground`}>{describeRules(s, tags)}</td>
                <td className={`${TD} tabular-nums`}>
                  <button type="button" onClick={() => onShowAddresses(s.id)} className="text-primary hover:underline">{formatNumber(s.addressCount)}</button>
                </td>
                <td className={`${TD} text-right`}>
                  <Button size="sm" variant="ghost" onClick={async () => {
                    if (await confirm({ title: "Delete segment", description: `Delete "${s.name}"? The addresses stay on the list.`, tone: "destructive" }))
                      remove.mutate(s.id);
                  }}>Delete</Button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </ListPanel>
      {editing !== undefined && <SegmentDialog segment={editing} tags={tags} onClose={() => setEditing(undefined)} />}
    </div>
  );
}

function SegmentDialog({ segment, tags, onClose }: { segment: MarketingSegment | null; tags: MarketingTag[]; onClose: () => void }) {
  const [name, setName] = React.useState(segment?.name ?? "");
  const [description, setDescription] = React.useState(segment?.description ?? "");
  const [rules, setRules] = React.useState<TagRules>({
    anyTagIds: segment?.anyTagIds ?? [], allTagIds: segment?.allTagIds ?? [], noneTagIds: segment?.noneTagIds ?? [],
  });
  const empty = rules.anyTagIds.length + rules.allTagIds.length + rules.noneTagIds.length === 0;
  const debounced = useDebounced(rules, 300);
  const reach = useQuery({
    queryKey: marketingKeys.reach(debounced),
    queryFn: () => marketingApi.reach(debounced),
    placeholderData: keepPreviousData,
    enabled: !empty,
  });
  const save = useMarketingMutation(() => marketingApi.saveSegment(segment?.id ?? null, { name, description, ...rules }),
    { success: "Segment saved.", failure: "Could not save the segment.", onDone: onClose });

  // A tag can be in one rule only.
  const picker = (key: keyof TagRules, label: string) => (
    <Field label={label}>
      <TagPicker label={label} tags={tags} value={rules[key]} onChange={(ids) => setRules({ ...rules, [key]: ids })}
        disabledIds={Object.entries(rules).filter(([k]) => k !== key).flatMap(([, ids]) => ids as string[])} />
    </Field>
  );

  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-h-[90vh] max-w-xl overflow-y-auto">
        <DialogHeader>
          <DialogTitle>{segment ? "Segment" : "New segment"}</DialogTitle>
          <DialogDescription>An address belongs to the segment when every rule you fill in fits.</DialogDescription>
        </DialogHeader>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (name.trim() && !empty) save.mutate(undefined); }}>
          <Field label="Name" htmlFor="sd-mk-seg-name"><Input id="sd-mk-seg-name" autoFocus value={name} maxLength={60} onChange={(e) => setName(e.target.value)} /></Field>
          <Field label="Description (optional)" htmlFor="sd-mk-seg-desc"><Input id="sd-mk-seg-desc" value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} /></Field>
          {picker("anyTagIds", "Has at least one of these tags")}
          {picker("allTagIds", "Has all of these tags")}
          {picker("noneTagIds", "Has none of these tags")}

          {!empty && reach.data && (
            <section className="rounded-lg border border-glass-strong bg-glass p-4 text-sm">
              <p className="font-medium text-foreground">
                {formatNumber(reach.data.total)} address{reach.data.total === 1 ? "" : "es"}
                {reach.data.blocked > 0 && `, ${formatNumber(reach.data.blocked)} blocked`}
              </p>
              {reach.data.categories.map((c) => (
                <div key={c.categoryId} className="mt-1 flex justify-between text-xs text-muted-foreground">
                  <span>{c.name}</span><span className="tabular-nums">can reach {formatNumber(c.reachable)}</span>
                </div>
              ))}
            </section>
          )}
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={!name.trim() || empty || save.isPending}>Save</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
