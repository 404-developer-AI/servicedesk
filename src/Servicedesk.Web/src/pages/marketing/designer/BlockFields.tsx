import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { AlignCenter, AlignLeft, AlignRight, ImagePlus, type LucideIcon } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { errorMessage } from "@/lib/http";
import { cn } from "@/lib/utils";
import { marketingTemplatesApi, type MailAlign, type MailBlock } from "@/lib/marketing-templates-api";
import { Field } from "../components/shared";
import { LinkField, MailTextEditor, TokenField } from "./fields";
import { ImageLibrary } from "./ImageLibrary";
import { ItemFields } from "./ItemFields";
import { uploadMailImage } from "./mailImage";
import { TicketFields } from "./TicketFields";

type Props = { block: MailBlock; onChange: (patch: Partial<MailBlock>) => void };

/// The settings of one block: its content, then its background.
export function BlockFields({ block, onChange }: Props) {
  return (<>
    <ContentFields block={block} onChange={onChange} />
    <Choice label="Background" value={block.tone ?? (block.type === "header" ? "dark" : "none")}
      onChange={(tone) => onChange({ tone: tone === "none" ? undefined : tone })}
      options={[
        ...(block.type === "header" ? [] : [{ value: "none" as const, label: "White" }]),
        { value: "light", label: "Light" }, { value: "dark", label: "Dark" }, { value: "accent", label: "Accent" },
      ]} />
  </>);
}

function ContentFields({ block: b, onChange }: Props) {
  const id = (name: string) => `sd-mk-${b.id}-${name}`;
  const align = <AlignField value={b.align ?? "left"} onChange={(v) => onChange({ align: v })} />;
  const line = (
    <Choice label="Line" value={b.variant === "accent" ? "accent" : "plain"} onChange={(v) => onChange({ variant: v === "accent" ? "accent" : undefined })}
      options={b.type === "divider" ? [{ value: "plain", label: "Thin" }, { value: "accent", label: "Accent colour" }]
        : [{ value: "plain", label: "None" }, { value: "accent", label: "Below the heading" }]} />
  );
  switch (b.type) {
    case "header":
      return (<>
        <TokenField id={id("text")} label="Title" value={b.text ?? ""} maxLength={300} onChange={(text) => onChange({ text })} />
        <TokenField id={id("note")} label="Line below the title (optional)" value={b.note ?? ""} maxLength={300} onChange={(note) => onChange({ note })} />
        <ImageField {...{ b, onChange }} altId={id("alt")} what="logo" removable />
        {b.imageId && (<>
          <RangeField id={id("size")} label="Logo width" unit=" px" min={60} max={400} step={10} value={b.size ?? 180} onChange={(size) => onChange({ size })} />
          <Choice label="Logo" value={b.variant === "inside" ? "inside" : "white"} onChange={(v) => onChange({ variant: v === "inside" ? "inside" : undefined })}
            options={[{ value: "white", label: "On white" }, { value: "inside", label: "On the colour" }]} />
        </>)}
        {align}
      </>);
    case "callout":
      return (<>
        <TokenField id={id("text")} label="Title (optional)" value={b.text ?? ""} maxLength={300} onChange={(text) => onChange({ text })} />
        <MailTextEditor label="Message" value={b.html ?? ""} onChange={(html) => onChange({ html })} />
      </>);
    case "facts":
    case "steps":
    case "columns":
      return <ItemFields block={b} onChange={onChange} />;
    case "divider":
      return line;
    case "heading":
      return (<>
        <TokenField id={id("text")} label="Heading" value={b.text ?? ""} maxLength={300} onChange={(text) => onChange({ text })} />
        {line}
        {align}
      </>);
    case "text":
      return (<>
        <MailTextEditor label="Text" value={b.html ?? ""} onChange={(html) => onChange({ html })} />
        {align}
      </>);
    case "button":
      return (<>
        <TokenField id={id("text")} label="Text on the button" value={b.text ?? ""} maxLength={300} onChange={(text) => onChange({ text })} />
        <Field label="Link" htmlFor={id("url")}><LinkField id={id("url")} value={b.url ?? ""} onChange={(url) => onChange({ url })} /></Field>
        {align}
      </>);
    case "ticket":
      return (<>
        <TokenField id={id("text")} label="Text on the button" value={b.text ?? ""} maxLength={300} onChange={(text) => onChange({ text })} />
        <TicketFields block={b} id={id} onChange={onChange} />
        {align}
      </>);
    case "image":
      return (<>
        <ImageField {...{ b, onChange }} altId={id("alt")} />
        <Field label="Link (optional)" htmlFor={id("url")}><LinkField id={id("url")} value={b.url ?? ""} onChange={(url) => onChange({ url })} /></Field>
        <RangeField id={id("size")} label="Width" unit="%" min={10} max={100} step={5} value={b.size ?? 100} onChange={(size) => onChange({ size })} />
        {align}
      </>);
    case "imageText":
      return (<>
        <ImageField {...{ b, onChange }} altId={id("alt")} />
        <Choice label="Image on the" value={b.side ?? "left"} onChange={(side) => onChange({ side })}
          options={[{ value: "left", label: "Left" }, { value: "right", label: "Right" }]} />
        <MailTextEditor label="Text next to the image" value={b.html ?? ""} onChange={(html) => onChange({ html })} />
      </>);
    case "spacer":
      return <RangeField id={id("size")} label="Height" unit=" px" min={8} max={120} step={4} value={b.size ?? 24} onChange={(size) => onChange({ size })} />;
    default:
      return null;
  }
}

function ImageField({ b, onChange, altId, what = "image", removable = false }: {
  b: MailBlock; onChange: Props["onChange"]; altId: string; what?: string; removable?: boolean;
}) {
  const [library, setLibrary] = React.useState(false);
  const input = React.useRef<HTMLInputElement>(null);
  const upload = useMutation({
    mutationFn: uploadMailImage,
    onSuccess: (imageId) => onChange({ imageId }),
    onError: (err) => toast.error(errorMessage(err, "Could not upload the image.")),
  });
  return (<>
    <div className="flex flex-wrap items-center gap-2">
      {b.imageId && <img src={marketingTemplatesApi.imageUrl(b.imageId)} alt="" className="h-14 w-20 rounded-md border border-glass object-contain" />}
      <Button type="button" size="sm" variant="outline" disabled={upload.isPending} onClick={() => input.current?.click()}>
        <ImagePlus className="mr-1.5 h-4 w-4" /> {upload.isPending ? "Uploading…" : b.imageId ? `Replace ${what}` : `Upload ${what}`}
      </Button>
      <Button type="button" size="sm" variant="ghost" onClick={() => setLibrary(true)}>From library</Button>
      {removable && b.imageId && <Button type="button" size="sm" variant="ghost" onClick={() => onChange({ imageId: undefined })}>Remove</Button>}
      <input ref={input} type="file" hidden accept="image/png,image/jpeg,image/gif,image/webp" aria-label="Image file"
        onChange={(e) => { const file = e.target.files?.[0]; e.target.value = ""; if (file) upload.mutate(file); }} />
    </div>
    {library && <ImageLibrary onPick={(imageId) => { onChange({ imageId }); setLibrary(false); }} onClose={() => setLibrary(false)} />}
    <Field label="Description" htmlFor={altId} hint="Shown when a mail program hides images, and read aloud by screen readers.">
      <Input id={altId} value={b.alt ?? ""} maxLength={300} onChange={(e) => onChange({ alt: e.target.value })} />
    </Field>
  </>);
}

function AlignField({ value, onChange }: { value: MailAlign; onChange: (v: MailAlign) => void }) {
  return (
    <Choice label="Position" value={value} onChange={onChange} options={[
      { value: "left", label: "Left", icon: AlignLeft },
      { value: "center", label: "Centre", icon: AlignCenter },
      { value: "right", label: "Right", icon: AlignRight },
    ]} />
  );
}

export function Choice<T extends string>({ label, value, onChange, options, hideLabel = false }: {
  label: string;
  value: T;
  onChange: (value: T) => void;
  options: { value: T; label: string; icon?: LucideIcon }[];
  hideLabel?: boolean;
}) {
  return (
    <div className="flex items-center gap-2">
      {!hideLabel && <span className="text-xs font-medium text-muted-foreground">{label}</span>}
      <div role="group" aria-label={label} className="inline-flex rounded-md border border-glass-strong bg-glass p-0.5">
        {options.map(({ value: v, label: text, icon: Icon }) => (
          <button key={v} type="button" aria-pressed={v === value} aria-label={text} title={text} onClick={() => onChange(v)}
            className={cn("rounded px-2 py-1 text-xs transition-colors",
              v === value ? "bg-primary/10 font-medium text-primary" : "text-muted-foreground hover:text-foreground")}>
            {Icon ? <Icon className="h-3.5 w-3.5" /> : text}
          </button>
        ))}
      </div>
    </div>
  );
}

function RangeField({ id, label, unit, value, onChange, ...range }: {
  id: string; label: string; unit: string; value: number; min: number; max: number; step: number; onChange: (v: number) => void;
}) {
  return (
    <div className="flex items-center gap-3">
      <label htmlFor={id} className="text-xs font-medium text-muted-foreground">{label}</label>
      <input id={id} type="range" value={value} {...range} className="flex-1 accent-primary" onChange={(e) => onChange(Number(e.target.value))} />
      <span className="w-12 text-right text-xs tabular-nums text-muted-foreground">{value}{unit}</span>
    </div>
  );
}
