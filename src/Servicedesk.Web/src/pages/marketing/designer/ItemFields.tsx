import { ArrowUp, Plus, Trash2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import type { MailBlock, MailBlockItem } from "@/lib/marketing-templates-api";
import { MAX_ITEMS } from "./design";
import { TokenField } from "./fields";
import { MAIL_ICONS } from "./mailIcons";

const NO_ICON = "none";
const LABELS = {
  facts: { title: "Value", text: "Label", add: "Add fact" },
  steps: { title: "Step", text: "Explanation", add: "Add step" },
  columns: { title: "Title", text: "Text", add: "Add column" },
};

/// The parts of a facts, steps or columns block.
export function ItemFields({ block, onChange }: { block: MailBlock; onChange: (patch: Partial<MailBlock>) => void }) {
  const items = block.items ?? [];
  const labels = LABELS[block.type as keyof typeof LABELS];
  const set = (next: MailBlockItem[]) => onChange({ items: next });
  const patch = (at: number, values: MailBlockItem) => set(items.map((item, i) => (i === at ? { ...item, ...values } : item)));
  const iconButton = "rounded p-1.5 text-muted-foreground/60 hover:text-foreground disabled:opacity-40";
  return (
    <div className="space-y-3">
      {items.map((item, i) => {
        const id = `sd-mk-${block.id}-${i}`;
        const name = `${labels.title} ${i + 1}`;
        return (
          // The position is the identity of an item: it has no id of its own.
          <div key={i} className="space-y-2 rounded-md border border-glass p-2.5">
            <div className="flex items-center gap-1">
              <Select value={item.icon ?? NO_ICON} onValueChange={(v) => patch(i, { icon: v === NO_ICON ? undefined : v })}>
                <SelectTrigger aria-label={`Icon of ${name}`} className="h-8 w-40 text-xs"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value={NO_ICON}>{block.type === "steps" ? "Number" : "No icon"}</SelectItem>
                  {Object.entries(MAIL_ICONS).map(([key, { icon: Icon, label }]) => (
                    <SelectItem key={key} value={key}><span className="flex items-center gap-2"><Icon className="h-4 w-4" /> {label}</span></SelectItem>
                  ))}
                </SelectContent>
              </Select>
              <button type="button" className={`ml-auto ${iconButton}`} title="Move up" aria-label={`Move ${name} up`} disabled={i === 0}
                onClick={() => set(items.map((x, n) => (n === i - 1 ? item : n === i ? items[i - 1] : x)))}><ArrowUp className="h-3.5 w-3.5" /></button>
              <button type="button" className={iconButton} title="Delete" aria-label={`Delete ${name}`} disabled={items.length === 1}
                onClick={() => set(items.filter((_, n) => n !== i))}><Trash2 className="h-3.5 w-3.5" /></button>
            </div>
            <TokenField id={`${id}-title`} label={name} value={item.title ?? ""} maxLength={300} onChange={(title) => patch(i, { title })} />
            <TokenField id={`${id}-text`} label={labels.text} value={item.text ?? ""} maxLength={300} onChange={(text) => patch(i, { text })} />
          </div>
        );
      })}
      {items.length < (MAX_ITEMS[block.type] ?? 0) && (
        <Button type="button" size="sm" variant="outline" onClick={() => set([...items, {}])}><Plus className="mr-1.5 h-4 w-4" /> {labels.add}</Button>
      )}
    </div>
  );
}
