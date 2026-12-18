import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { formatNumber } from "@/lib/format";
import { marketingApi, marketingKeys, type MarketingTag } from "@/lib/marketing-api";
import { ListPanel, TD, TH, TableHead } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

export function TagsTab() {
  const list = useQuery({ queryKey: marketingKeys.tags(), queryFn: marketingApi.tags });
  const [name, setName] = React.useState("");
  const create = useMarketingMutation(marketingApi.createTag, { failure: "Could not add the tag.", onDone: () => setName("") });
  const tags = list.data ?? [];
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (name.trim()) create.mutate(name.trim()); }}>
        <Input value={name} maxLength={60} placeholder="New tag" aria-label="New tag" className="w-64" onChange={(e) => setName(e.target.value)} />
        <Button type="submit" disabled={!name.trim() || create.isPending}>Add tag</Button>
      </form>
      <ListPanel query={list} isEmpty={tags.length === 0} empty="No tags yet. Use tags to group addresses, for example per product or type of customer.">
        <table className="w-full text-sm">
          <TableHead>
            <th className={TH}>Tag</th><th className={TH}>Addresses</th><th className={TH}>Used in segments</th><th className={TH} />
          </TableHead>
          <tbody className="divide-y divide-glass">{tags.map((t) => <TagRow key={t.id} tag={t} />)}</tbody>
        </table>
      </ListPanel>
    </div>
  );
}

function TagRow({ tag }: { tag: MarketingTag }) {
  const confirm = useConfirm();
  const [name, setName] = React.useState<string | null>(null);
  const rename = useMarketingMutation((n: string) => marketingApi.renameTag(tag.id, n),
    { success: "Tag renamed.", failure: "Could not rename the tag.", onDone: () => setName(null) });
  const remove = useMarketingMutation(() => marketingApi.deleteTag(tag.id), { success: "Tag deleted.", failure: "Could not delete the tag." });
  const inUse = tag.segmentCount > 0;
  return (
    <tr className="hover:bg-glass/60">
      <td className={TD}>
        {name === null ? <span className="font-medium text-foreground">{tag.name}</span> : (
          <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (name.trim()) rename.mutate(name.trim()); }}>
            <Input autoFocus value={name} maxLength={60} aria-label="Tag name" className="h-8 w-48" onChange={(e) => setName(e.target.value)} />
            <Button size="sm" type="submit" disabled={!name.trim() || rename.isPending}>Save</Button>
            <Button size="sm" type="button" variant="ghost" onClick={() => setName(null)}>Cancel</Button>
          </form>
        )}
      </td>
      <td className={`${TD} tabular-nums`}>{formatNumber(tag.addressCount)}</td>
      <td className={`${TD} tabular-nums`}>{formatNumber(tag.segmentCount)}</td>
      <td className={`${TD} text-right`}>
        <Button size="sm" variant="ghost" onClick={() => setName(tag.name)}>Rename</Button>
        <Button size="sm" variant="ghost" disabled={inUse || remove.isPending}
          title={inUse ? "A segment uses this tag. Change that segment first." : undefined}
          onClick={async () => {
            if (await confirm({
              title: "Delete tag",
              description: `Delete "${tag.name}" and remove it from ${formatNumber(tag.addressCount)} address${tag.addressCount === 1 ? "" : "es"}? The addresses stay on the list.`,
              tone: "destructive",
            })) remove.mutate(undefined);
          }}>Delete</Button>
      </td>
    </tr>
  );
}
