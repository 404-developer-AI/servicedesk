import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { useConfirm } from "@/components/ConfirmDialog";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { marketingApi, marketingKeys, type ConsentBasis, type MarketingAddress } from "@/lib/marketing-api";
import { ConsentFields, Field, TagPicker } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

/// Adds (`id` null) or edits one address. The e-mail itself is fixed once
/// saved: unsubscribes belong to the address, not to the person.
export function AddressDialog({ id, onClose }: { id: string | null; onClose: () => void }) {
  const existing = useQuery({
    queryKey: marketingKeys.address(id ?? ""),
    queryFn: () => marketingApi.address(id!),
    enabled: id !== null,
    // A refetch must not replace what is being typed.
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  });
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-h-[90vh] max-w-xl overflow-y-auto">
        <DialogHeader>
          <DialogTitle>{id ? "Address" : "New address"}</DialogTitle>
          <DialogDescription>
            {id ? "To use another e-mail address, add it as a new one." : "Only added to the marketing list, not to your contacts."}
          </DialogDescription>
        </DialogHeader>
        {id === null ? <AddressForm address={null} onClose={onClose} />
          : existing.isError ? <p className="text-sm text-destructive">This address is no longer on the list.</p>
          : existing.data ? <AddressForm address={existing.data} onClose={onClose} />
          : <Skeleton className="h-64 w-full" />}
      </DialogContent>
    </Dialog>
  );
}

function AddressForm({ address, onClose }: { address: MarketingAddress | null; onClose: () => void }) {
  const confirm = useConfirm();
  const tags = useQuery({ queryKey: marketingKeys.tags(), queryFn: marketingApi.tags }).data ?? [];
  const categories = useQuery({ queryKey: marketingKeys.categories(), queryFn: marketingApi.categories }).data ?? [];
  const [email, setEmail] = React.useState(address?.email ?? "");
  const [firstName, setFirstName] = React.useState(address?.firstName ?? "");
  const [lastName, setLastName] = React.useState(address?.lastName ?? "");
  const [companyName, setCompanyName] = React.useState(address?.companyName ?? "");
  const [basis, setBasis] = React.useState<ConsentBasis | null>(address?.consentBasis ?? null);
  const [note, setNote] = React.useState(address?.consentNote ?? "");
  const [tagIds, setTagIds] = React.useState(address?.tagIds ?? []);

  const save = useMarketingMutation(
    async () => {
      const input = { email, firstName, lastName, companyName, consentBasis: basis!, consentNote: note, tagIds };
      if (address) await marketingApi.updateAddress(address.id, input);
      else await marketingApi.createAddress(input);
    },
    { success: "Address saved.", failure: "Could not save the address.", onDone: onClose },
  );
  const remove = useMarketingMutation(() => marketingApi.deleteAddress(address!.id),
    { success: "Address deleted.", failure: "Could not delete the address.", onDone: onClose });

  const askRemove = async () => {
    if (await confirm({
      title: "Delete address",
      description: `Remove ${address!.email} from the marketing list? Unsubscribes and blocks are kept, so a later import can't mail them by accident.`,
      tone: "destructive",
    })) remove.mutate(undefined);
  };

  const status = !address ? null
    : address.blockedReason ? "Blocked: gets no mail at all."
    : address.optedOutOfAll ? "Unsubscribed from all marketing mail."
    : address.optedOutCategoryIds.length > 0
      ? `Unsubscribed from: ${address.optedOutCategoryIds.map((c) => categories.find((x) => x.id === c)?.name ?? "…").join(", ")}.`
      : null;

  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (basis && email.trim()) save.mutate(undefined); }}>
      {status && <p className="rounded-md border border-destructive/30 bg-destructive/5 px-3 py-2 text-sm text-foreground">{status}</p>}
      <Field label="E-mail" htmlFor="sd-mk-email">
        <Input id="sd-mk-email" type="email" value={email} maxLength={254} disabled={!!address} autoFocus={!address}
          onChange={(e) => setEmail(e.target.value)} />
      </Field>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="First name" htmlFor="sd-mk-first"><Input id="sd-mk-first" value={firstName} maxLength={200} onChange={(e) => setFirstName(e.target.value)} /></Field>
        <Field label="Last name" htmlFor="sd-mk-last"><Input id="sd-mk-last" value={lastName} maxLength={200} onChange={(e) => setLastName(e.target.value)} /></Field>
      </div>
      <Field label="Company" htmlFor="sd-mk-company"><Input id="sd-mk-company" value={companyName} maxLength={200} onChange={(e) => setCompanyName(e.target.value)} /></Field>
      <ConsentFields basis={basis} note={note} onBasis={setBasis} onNote={setNote} />
      <Field label="Tags"><TagPicker label="Tags" tags={tags} value={tagIds} onChange={setTagIds} allowCreate /></Field>
      <DialogFooter>
        {address && (
          <Button type="button" variant="ghost" className="mr-auto text-destructive" disabled={remove.isPending} onClick={() => void askRemove()}>
            Delete
          </Button>
        )}
        <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
        <Button type="submit" disabled={!basis || !email.trim() || save.isPending}>Save</Button>
      </DialogFooter>
    </form>
  );
}
