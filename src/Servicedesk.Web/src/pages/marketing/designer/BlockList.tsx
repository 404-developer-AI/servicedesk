import * as React from "react";
import {
  DndContext, KeyboardSensor, PointerSensor, closestCenter, useSensor, useSensors, type DragEndEvent,
} from "@dnd-kit/core";
import { SortableContext, arrayMove, sortableKeyboardCoordinates, useSortable, verticalListSortingStrategy } from "@dnd-kit/sortable";
import { CSS } from "@dnd-kit/utilities";
import {
  CalendarRange, Columns3, Copy, GripVertical, Heading, Image, ListOrdered, Megaphone, Minus, MousePointerClick, MoveVertical, PanelLeft, PanelTop, Plus,
  TicketPlus, Trash2, Type, type LucideIcon,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { cn } from "@/lib/utils";
import type { MarketingBrand } from "@/lib/marketing-api";
import type { MailBlock, MailBlockType } from "@/lib/marketing-templates-api";
import { BLOCK_LABELS, MAX_BLOCKS, blockSummary, insertAfter, newBlock, newHeader } from "./design";
import { BlockFields } from "./BlockFields";

const ICONS: Record<MailBlockType, LucideIcon> = {
  header: PanelTop, heading: Heading, text: Type, callout: Megaphone, facts: CalendarRange, steps: ListOrdered, columns: Columns3, image: Image, imageText: PanelLeft, button: MousePointerClick, ticket: TicketPlus, divider: Minus, spacer: MoveVertical,
};

/// The blocks of the mail: drag to order, click to edit in place.
export function BlockList({ blocks, brand, selectedId, problemIds, onSelect, onChange }: {
  blocks: MailBlock[];
  brand: MarketingBrand | undefined;
  selectedId: string | null;
  problemIds: Set<string>;
  onSelect: (id: string | null) => void;
  /** Gets the latest blocks, so a late upload never undoes other edits. */
  onChange: (update: (blocks: MailBlock[]) => MailBlock[]) => void;
}) {
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 4 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );
  const onDragEnd = ({ active, over }: DragEndEvent) => {
    if (!over || active.id === over.id) return;
    onChange((list) => {
      const from = list.findIndex((b) => b.id === active.id);
      const to = list.findIndex((b) => b.id === over.id);
      return from < 0 || to < 0 ? list : arrayMove(list, from, to);
    });
  };
  const add = (block: MailBlock, afterId: string | null) => {
    onChange((list) => insertAfter(list, afterId, [block]));
    onSelect(block.id);
  };
  const full = blocks.length >= MAX_BLOCKS;
  return (
    <div className="space-y-2">
      <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={onDragEnd}>
        <SortableContext items={blocks.map((b) => b.id)} strategy={verticalListSortingStrategy}>
          <ol className="space-y-2" aria-label="Blocks of the mail">
            {blocks.map((b) => (
              <BlockRow
                key={b.id}
                block={b}
                open={b.id === selectedId}
                problem={problemIds.has(b.id)}
                onToggle={() => onSelect(b.id === selectedId ? null : b.id)}
                onPatch={(patch) => onChange((list) => list.map((x) => (x.id === b.id ? { ...x, ...patch } : x)))}
                onCopy={full ? undefined : () => add(newBlock(b.type, b), b.id)}
                onRemove={() => onChange((list) => list.filter((x) => x.id !== b.id))}
              />
            ))}
          </ol>
        </SortableContext>
      </DndContext>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button type="button" variant="outline" className="w-full" disabled={full}><Plus className="mr-1.5 h-4 w-4" /> Add block</Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="center" className="w-56">
          {(Object.keys(BLOCK_LABELS) as MailBlockType[]).map((type) => {
            const Icon = ICONS[type];
            return (
              <DropdownMenuItem key={type} onSelect={() => add(type === "header" ? newHeader(brand) : newBlock(type), selectedId)}>
                <Icon className="mr-2 h-4 w-4 text-muted-foreground" /> {BLOCK_LABELS[type]}
              </DropdownMenuItem>
            );
          })}
        </DropdownMenuContent>
      </DropdownMenu>
    </div>
  );
}

function BlockRow({ block, open, problem, onToggle, onPatch, onCopy, onRemove }: {
  block: MailBlock;
  open: boolean;
  problem: boolean;
  onToggle: () => void;
  onPatch: (patch: Partial<MailBlock>) => void;
  onCopy?: () => void;
  onRemove: () => void;
}) {
  const { attributes, listeners, setNodeRef, transform, transition, isDragging } = useSortable({ id: block.id });
  const row = React.useRef<HTMLLIElement | null>(null);
  React.useEffect(() => { if (open) row.current?.scrollIntoView({ block: "nearest" }); }, [open]);
  const Icon = ICONS[block.type];
  const label = BLOCK_LABELS[block.type];
  const iconButton = "rounded p-1.5 text-muted-foreground/60 hover:text-foreground disabled:opacity-40";
  return (
    <li
      ref={(el) => { setNodeRef(el); row.current = el; }}
      style={{ transform: CSS.Transform.toString(transform), transition }}
      className={cn("rounded-md border bg-glass", open ? "border-primary/50" : "border-glass-strong", isDragging && "opacity-70 shadow-lg")}
    >
      <div className="flex items-center gap-1 px-1.5 py-1">
        <button type="button" title="Drag to move" aria-label={`Move ${label}`}
          className="cursor-grab rounded p-1 text-muted-foreground/50 hover:text-foreground active:cursor-grabbing" {...attributes} {...listeners}>
          <GripVertical className="h-4 w-4" />
        </button>
        <button type="button" aria-expanded={open} onClick={onToggle} className="flex min-w-0 flex-1 items-center gap-2 py-1 text-left text-sm">
          <Icon className="h-4 w-4 shrink-0 text-muted-foreground" />
          <span className="shrink-0 font-medium text-foreground">{label}</span>
          <span className="truncate text-xs text-muted-foreground">{blockSummary(block)}</span>
          {problem && <span className="ml-auto h-2 w-2 shrink-0 rounded-full bg-destructive" title="Needs attention before you can send this mail" />}
        </button>
        <button type="button" title="Copy block" aria-label={`Copy ${label}`} disabled={!onCopy} onClick={onCopy} className={iconButton}><Copy className="h-3.5 w-3.5" /></button>
        <button type="button" title="Delete block" aria-label={`Delete ${label}`} onClick={onRemove} className={iconButton}><Trash2 className="h-3.5 w-3.5" /></button>
      </div>
      {open && (
        <div className="space-y-3 border-t border-glass p-3"><BlockFields block={block} onChange={onPatch} /></div>
      )}
    </li>
  );
}
