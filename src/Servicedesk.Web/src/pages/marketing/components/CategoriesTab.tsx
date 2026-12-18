import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Plus, ShieldAlert } from "lucide-react";
import { useAuth } from "@/auth/authStore";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { cn } from "@/lib/utils";
import { marketingApi, marketingKeys, type MarketingCategory, type MarketingCategoryKind } from "@/lib/marketing-api";
import { Chip, Field, ListPanel, TD, TH, TableHead } from "./shared";
import { useMarketingMutation } from "./useMarketingMutation";

/// Mail categories: what a recipient can unsubscribe from. A service category
/// can't be unsubscribed from, so only an admin adds or changes one.
export function CategoriesTab() {
  const isAdmin = useAuth().user?.role === "Admin";
  const list = useQuery({ queryKey: marketingKeys.categories(), queryFn: marketingApi.categories });
  const [editing, setEditing] = React.useState<MarketingCategory | null | undefined>(undefined);
  const categories = list.data ?? [];
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <Button size="sm" onClick={() => setEditing(null)}><Plus className="mr-1.5 h-4 w-4" /> New category</Button>
        <p className="text-xs text-muted-foreground">Recipients see these names and descriptions on the unsubscribe page.</p>
      </div>
      <ListPanel query={list} isEmpty={categories.length === 0} empty="No categories yet. Add one for each kind of mail, for example Newsletter or Promotions.">
        <table className="w-full text-sm">
          <TableHead><th className={TH}>Category</th><th className={TH}>Type</th><th className={TH}>Status</th><th className={TH} /></TableHead>
          <tbody className="divide-y divide-glass">
            {categories.map((c) => (
              <tr key={c.id} className="hover:bg-glass/60">
                <td className={TD}>
                  <div className="font-medium text-foreground">{c.name}</div>
                  <div className="text-[11px] text-muted-foreground">{c.description}</div>
                </td>
                <td className={TD}>
                  {c.kind === "Service" ? <Chip tone="primary">Service — no unsubscribe</Chip> : <Chip>Marketing — can unsubscribe</Chip>}
                </td>
                <td className={`${TD} text-muted-foreground`}>{c.isActive ? "Active" : "Not in use"}</td>
                <td className={`${TD} text-right`}>
                  <Button size="sm" variant="ghost" disabled={c.kind === "Service" && !isAdmin}
                    title={c.kind === "Service" && !isAdmin ? "Only an administrator can change a service category." : undefined}
                    onClick={() => setEditing(c)}>Edit</Button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </ListPanel>
      {editing !== undefined && <CategoryDialog category={editing} isAdmin={isAdmin} onClose={() => setEditing(undefined)} />}
    </div>
  );
}

function CategoryDialog({ category, isAdmin, onClose }: { category: MarketingCategory | null; isAdmin: boolean; onClose: () => void }) {
  const [name, setName] = React.useState(category?.name ?? "");
  const [description, setDescription] = React.useState(category?.description ?? "");
  const [kind, setKind] = React.useState<MarketingCategoryKind>(category?.kind ?? "Marketing");
  const [isActive, setIsActive] = React.useState(category?.isActive ?? true);
  const save = useMarketingMutation(
    async () => {
      if (category) await marketingApi.updateCategory(category.id, { name, description, isActive });
      else await marketingApi.createCategory({ name, description, kind });
    },
    { success: "Category saved.", failure: "Could not save the category.", onDone: onClose },
  );
  const option = (value: MarketingCategoryKind, title: string, hint: string, disabled = false) => (
    <label className={cn("flex items-start gap-2 text-sm", disabled ? "opacity-50" : "cursor-pointer")}>
      <input type="radio" name="sd-mk-kind" className="mt-1" checked={kind === value} disabled={disabled} onChange={() => setKind(value)} />
      <span>{title}<span className="block text-[11px] text-muted-foreground">{hint}</span></span>
    </label>
  );
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="max-w-lg">
        <DialogHeader>
          <DialogTitle>{category ? "Mail category" : "New mail category"}</DialogTitle>
          <DialogDescription>
            {category ? "The type is fixed once a category exists. Stop using it instead of deleting it, so unsubscribes are kept." : "The type can't be changed later."}
          </DialogDescription>
        </DialogHeader>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (name.trim()) save.mutate(undefined); }}>
          <Field label="Name" htmlFor="sd-mk-cat-name"><Input id="sd-mk-cat-name" autoFocus value={name} maxLength={60} onChange={(e) => setName(e.target.value)} /></Field>
          <Field label="Description for recipients" htmlFor="sd-mk-cat-desc">
            <Input id="sd-mk-cat-desc" value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} placeholder="e.g. News about our products, about once a month" />
          </Field>
          {!category && (
            <fieldset className="space-y-2">
              <legend className="mb-1 text-xs font-medium text-muted-foreground">Type</legend>
              {option("Marketing", "Marketing", "Newsletters, promotions. Recipients can always unsubscribe.")}
              {option("Service", "Service", isAdmin ? "Security warnings, maintenance. Recipients can't unsubscribe." : "Only an administrator can add a service category.", !isAdmin)}
            </fieldset>
          )}
          {kind === "Service" && (
            <p className="flex gap-2 rounded-md border border-destructive/30 bg-destructive/5 px-3 py-2 text-xs text-foreground">
              <ShieldAlert className="h-4 w-4 shrink-0 text-destructive" />
              Use this only for notices your customers need. A mail that also sells something is advertising and must offer an unsubscribe.
            </p>
          )}
          {category && (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} /> In use
            </label>
          )}
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>Cancel</Button>
            <Button type="submit" disabled={!name.trim() || save.isPending}>Save</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
