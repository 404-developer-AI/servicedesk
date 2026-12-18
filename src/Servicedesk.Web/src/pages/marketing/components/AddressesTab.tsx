import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { TablePager } from "@/components/TablePager";
import { useDebounced } from "@/hooks/useDebounced";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDate } from "@/lib/dateFormat";
import { formatNumber } from "@/lib/format";
import {
  CONSENT_LABELS, marketingApi, marketingKeys,
  type AddressFilter, type AddressStatus, type MarketingAddress, type MarketingTag,
} from "@/lib/marketing-api";
import { Chip, ListPanel, TD, TH, TableHead, TagPicker } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

const ANY = "any";

/// The address list: search, filter by tag / segment / status, and change the
/// tags of the selected rows (only rows on the current page).
export function AddressesTab({ segmentId, onSegmentChange, onOpen }: {
  segmentId: string | null;
  onSegmentChange: (id: string | null) => void;
  onOpen: (id: string) => void;
}) {
  const zone = useServerTimeZone();
  const [search, setSearch] = React.useState("");
  const [tagId, setTagId] = React.useState<string | null>(null);
  const [status, setStatus] = React.useState<AddressStatus>("all");
  const [page, setPage] = React.useState(1);
  const [selected, setSelected] = React.useState<string[]>([]);
  const q = useDebounced(search, 300);

  // Another filter or page shows other rows: start on page 1, nothing selected.
  React.useEffect(() => { setPage(1); }, [q, tagId, segmentId, status]);
  React.useEffect(() => { setSelected([]); }, [q, tagId, segmentId, status, page]);

  const filter: AddressFilter = { q, tagId, segmentId, status, page };
  const list = useQuery({
    queryKey: marketingKeys.addresses(filter),
    queryFn: () => marketingApi.addresses(filter),
    placeholderData: keepPreviousData,
  });
  const tags = useQuery({ queryKey: marketingKeys.tags(), queryFn: marketingApi.tags }).data ?? [];
  const segments = useQuery({ queryKey: marketingKeys.segments(), queryFn: marketingApi.segments }).data ?? [];
  const rows = list.data?.items ?? [];
  const total = list.data?.total ?? 0;
  const totalPages = Math.max(1, Math.ceil(total / (list.data?.pageSize ?? 50)));
  const allSelected = rows.length > 0 && rows.every((r) => selected.includes(r.id));
  const filtered = !!q || !!tagId || !!segmentId || status !== "all";

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <Input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search name, company or e-mail"
          aria-label="Search addresses" className="w-64" maxLength={200} />
        <FilterSelect label="Tag" all="All tags" value={tagId} onChange={setTagId} options={tags} />
        <FilterSelect label="Segment" all="All segments" value={segmentId} onChange={onSegmentChange} options={segments} />
        <Select value={status} onValueChange={(v) => setStatus(v as AddressStatus)}>
          <SelectTrigger className="w-44" aria-label="Status"><SelectValue /></SelectTrigger>
          <SelectContent>
            <SelectItem value="all">Any status</SelectItem>
            <SelectItem value="optedout">Unsubscribed</SelectItem>
            <SelectItem value="blocked">Blocked</SelectItem>
          </SelectContent>
        </Select>
        <span className="ml-auto text-xs tabular-nums text-muted-foreground">
          {formatNumber(total)} address{total === 1 ? "" : "es"}
        </span>
      </div>

      {selected.length > 0 && <BulkTags ids={selected} tags={tags} onDone={() => setSelected([])} />}

      <ListPanel query={list} isEmpty={rows.length === 0}
        empty={filtered ? "No addresses match this filter." : "No addresses yet. Import a CSV file or add one by hand."}>
        <table className="w-full text-sm">
          <TableHead>
            <th className="w-10 px-3 py-2.5">
              <input type="checkbox" aria-label="Select all on this page" checked={allSelected}
                onChange={() => setSelected(allSelected ? [] : rows.map((r) => r.id))} />
            </th>
            <th className={TH}>Address</th>
            <th className={TH}>Company</th>
            <th className={TH}>Tags</th>
            <th className={TH}>Status</th>
            <th className={TH}>May be mailed because</th>
            <th className={TH}>Added</th>
          </TableHead>
          <tbody className="divide-y divide-glass">
            {rows.map((r) => (
              <tr key={r.id} className="hover:bg-glass/60">
                <td className="px-3 py-2.5">
                  <input type="checkbox" aria-label={`Select ${r.email}`} checked={selected.includes(r.id)}
                    onChange={(e) => setSelected((s) => (e.target.checked ? [...s, r.id] : s.filter((x) => x !== r.id)))} />
                </td>
                <td className={TD}>
                  <button type="button" onClick={() => onOpen(r.id)} className="text-left font-medium text-foreground hover:text-primary">
                    {r.email}
                  </button>
                  <div className="text-[11px] text-muted-foreground">{`${r.firstName} ${r.lastName}`.trim()}</div>
                </td>
                <td className={`${TD} text-muted-foreground`}>{r.companyName || "—"}</td>
                <td className={TD}><TagChips ids={r.tagIds} tags={tags} /></td>
                <td className={TD}><StatusChip address={r} /></td>
                <td className={`${TD} text-muted-foreground`} title={r.consentNote || undefined}>{CONSENT_LABELS[r.consentBasis]}</td>
                <td className={`${TD} text-muted-foreground`}>{formatDate(r.createdUtc, zone)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </ListPanel>

      {totalPages > 1 && (
        <TablePager page={page} totalPages={totalPages} detail={`${formatNumber(total)} addresses`}
          busy={list.isFetching} onPageChange={setPage} />
      )}
    </div>
  );
}

function FilterSelect({ label, all, value, onChange, options }: {
  label: string;
  all: string;
  value: string | null;
  onChange: (id: string | null) => void;
  options: { id: string; name: string }[];
}) {
  return (
    <Select value={value ?? ANY} onValueChange={(v) => onChange(v === ANY ? null : v)}>
      <SelectTrigger className="w-44" aria-label={label}><SelectValue /></SelectTrigger>
      <SelectContent>
        <SelectItem value={ANY}>{all}</SelectItem>
        {options.map((o) => <SelectItem key={o.id} value={o.id}>{o.name}</SelectItem>)}
      </SelectContent>
    </Select>
  );
}

function TagChips({ ids, tags }: { ids: string[]; tags: MarketingTag[] }) {
  return (
    <div className="flex flex-wrap gap-1">
      {ids.map((id) => {
        const tag = tags.find((t) => t.id === id);
        return tag ? <Chip key={id}>{tag.name}</Chip> : null;
      })}
    </div>
  );
}

function StatusChip({ address }: { address: MarketingAddress }) {
  if (address.blockedReason) return <Chip tone="danger" title="Gets no mail at all">Blocked</Chip>;
  if (address.optedOutOfAll) return <Chip tone="danger" title="Gets service messages only">Unsubscribed from all</Chip>;
  const n = address.optedOutCategoryIds.length;
  if (n > 0) return <Chip title="Unsubscribed from some mail categories">Unsubscribed from {n}</Chip>;
  return <span className="text-xs text-muted-foreground">Active</span>;
}

function BulkTags({ ids, tags, onDone }: { ids: string[]; tags: MarketingTag[]; onDone: () => void }) {
  const [picked, setPicked] = React.useState<string[]>([]);
  const change = useMarketingMutation(
    (add: boolean) => marketingApi.changeTags(ids, add ? picked : [], add ? [] : picked),
    { success: "Tags changed.", failure: "Could not change the tags.", onDone },
  );
  const blocked = picked.length === 0 || change.isPending;
  return (
    <div className="flex flex-wrap items-center gap-3 rounded-lg border border-primary/30 bg-primary/5 px-3 py-2">
      <span className="text-xs font-medium text-foreground">{ids.length} selected</span>
      <TagPicker label="Tags to add or remove" tags={tags} value={picked} onChange={setPicked} allowCreate />
      <div className="ml-auto flex gap-2">
        <Button size="sm" disabled={blocked} onClick={() => change.mutate(true)}>Add tags</Button>
        <Button size="sm" variant="outline" disabled={blocked} onClick={() => change.mutate(false)}>Remove tags</Button>
      </div>
    </div>
  );
}
