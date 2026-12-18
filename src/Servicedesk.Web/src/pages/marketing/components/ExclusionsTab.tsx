import * as React from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useAuth } from "@/auth/authStore";
import { useConfirm } from "@/components/ConfirmDialog";
import { TablePager } from "@/components/TablePager";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useDebounced } from "@/hooks/useDebounced";
import { useServerTimeZone } from "@/hooks/useServerTime";
import { formatDateTime } from "@/lib/dateFormat";
import { formatNumber } from "@/lib/format";
import { marketingApi, marketingKeys, type MarketingCategory, type MarketingExclusion } from "@/lib/marketing-api";
import { Chip, Field, ListPanel, TD, TH, TableHead } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

const ALL = "all";

/// Everyone who must not be mailed, also addresses no longer on the list.
/// Agents can add; only an admin can undo, because that mails someone who
/// said no.
export function ExclusionsTab() {
  const zone = useServerTimeZone();
  const confirm = useConfirm();
  const isAdmin = useAuth().user?.role === "Admin";
  const [search, setSearch] = React.useState("");
  const [page, setPage] = React.useState(1);
  const [adding, setAdding] = React.useState<"optout" | "block" | null>(null);
  const q = useDebounced(search, 300);
  React.useEffect(() => { setPage(1); }, [q]);
  const list = useQuery({
    queryKey: marketingKeys.exclusions(q, page),
    queryFn: () => marketingApi.exclusions(q, page),
    placeholderData: keepPreviousData,
  });
  const categories = useQuery({ queryKey: marketingKeys.categories(), queryFn: marketingApi.categories }).data ?? [];
  const clear = useMarketingMutation(marketingApi.clearOptOuts, { success: "Unsubscribe undone.", failure: "Could not undo the unsubscribe." });
  const unblock = useMarketingMutation(marketingApi.unblock, { success: "Address unblocked.", failure: "Could not unblock the address." });
  const rows = list.data?.items ?? [];
  const total = list.data?.total ?? 0;
  const totalPages = Math.max(1, Math.ceil(total / (list.data?.pageSize ?? 50)));

  const askClear = async (email: string) => {
    if (await confirm({
      title: "Undo unsubscribe",
      description: `${email} will get marketing mail again. Only do this when they asked for it. It is recorded in the audit log.`,
      confirmLabel: "Undo unsubscribe",
    })) clear.mutate(email);
  };

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <Input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search e-mail" aria-label="Search unsubscribed addresses" className="w-64" maxLength={200} />
        <Button variant="outline" onClick={() => setAdding("optout")}>Unsubscribe someone</Button>
        <Button variant="outline" onClick={() => setAdding("block")}>Block an address</Button>
      </div>
      <ListPanel query={list} isEmpty={rows.length === 0} empty={q ? "No address matches this search." : "Nobody unsubscribed and no address is blocked."}>
        <table className="w-full text-sm">
          <TableHead><th className={TH}>Address</th><th className={TH}>Gets no mail about</th><th className={TH}>Last change</th><th className={TH} /></TableHead>
          <tbody className="divide-y divide-glass">
            {rows.map((r) => (
              <tr key={r.email} className="hover:bg-glass/60">
                <td className={TD}>
                  <div className="font-medium text-foreground">{r.email}</div>
                  {!r.onList && <div className="text-[11px] text-muted-foreground">Not on the list</div>}
                </td>
                <td className={TD}><ExclusionChips row={r} categories={categories} /></td>
                <td className={`${TD} text-muted-foreground`}>{formatDateTime(r.lastChangeUtc, zone)}</td>
                <td className={`${TD} text-right`}>
                  {isAdmin && (r.optedOutOfAll || r.optedOutCategoryIds.length > 0) && (
                    <Button size="sm" variant="ghost" disabled={clear.isPending} onClick={() => void askClear(r.email)}>Undo unsubscribe</Button>
                  )}
                  {isAdmin && r.blockedReason && (
                    <Button size="sm" variant="ghost" disabled={unblock.isPending} onClick={() => unblock.mutate(r.email)}>Unblock</Button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </ListPanel>
      {totalPages > 1 && (
        <TablePager page={page} totalPages={totalPages} detail={`${formatNumber(total)} addresses`} busy={list.isFetching} onPageChange={setPage} />
      )}
      {adding && <ExcludeDialog mode={adding} categories={categories} onClose={() => setAdding(null)} />}
    </div>
  );
}

function ExclusionChips({ row, categories }: { row: MarketingExclusion; categories: MarketingCategory[] }) {
  return (
    <div className="flex flex-wrap gap-1">
      {row.blockedReason && <Chip tone="danger" title={row.blockedNote || undefined}>Everything (blocked)</Chip>}
      {row.optedOutOfAll && <Chip tone="danger">All marketing</Chip>}
      {row.optedOutCategoryIds.map((id) => <Chip key={id}>{categories.find((c) => c.id === id)?.name ?? "…"}</Chip>)}
    </div>
  );
}

function ExcludeDialog({ mode, categories, onClose }: { mode: "optout" | "block"; categories: MarketingCategory[]; onClose: () => void }) {
  const [email, setEmail] = React.useState("");
  const [categoryId, setCategoryId] = React.useState(ALL);
  const [note, setNote] = React.useState("");
  const blocking = mode === "block";
  const save = useMarketingMutation(
    () => (blocking ? marketingApi.block(email, note) : marketingApi.optOut(email, categoryId === ALL ? null : categoryId)),
    { success: blocking ? "Address blocked." : "Unsubscribed.", failure: "Could not save this.", onDone: onClose },
  );
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-w-md">
        <DialogHeader>
          <DialogTitle>{blocking ? "Block an address" : "Unsubscribe someone"}</DialogTitle>
          <DialogDescription>
            {blocking ? "A blocked address gets no mail from here at all, service messages included." : "For someone who asked by phone or mail. Service messages still reach them."}
          </DialogDescription>
        </DialogHeader>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (email.trim()) save.mutate(undefined); }}>
          <Field label="E-mail" htmlFor="sd-mk-ex-email"><Input id="sd-mk-ex-email" type="email" autoFocus value={email} maxLength={254} onChange={(e) => setEmail(e.target.value)} /></Field>
          {blocking ? (
            <Field label="Note (optional)" htmlFor="sd-mk-ex-note"><Input id="sd-mk-ex-note" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} /></Field>
          ) : (
            <Field label="From">
              <Select value={categoryId} onValueChange={setCategoryId}>
                <SelectTrigger aria-label="Unsubscribe from"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value={ALL}>All marketing mail</SelectItem>
                  {categories.filter((c) => c.kind === "Marketing").map((c) => <SelectItem key={c.id} value={c.id}>{c.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </Field>
          )}
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={!email.trim() || save.isPending}>{blocking ? "Block" : "Unsubscribe"}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
