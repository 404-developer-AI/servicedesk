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
import { uploadMailImage } from "./mailImage";
import { TicketFields } from "./TicketFields";

type Props = { block: MailBlock; onChange: (patch: Partial<MailBlock>) => void };

/// The settings of one block.
export function BlockFields({ block: b, onChange }: Props) {
  const id = (name: string) => `sd-mk-${b.id}-${name}`;
  const align = <AlignField value={b.align ?? "left"} onChange={(v) => onChange({ align: v })} />;
  switch (b.type) {
    case "heading":
      return (<>
        <TokenField id={id("text")} label="Heading" value={b.text ?? ""} maxLength={300} onChange={(text) => onChange({ text })} />
        {align}
      </>);
    case "text":
      return <MailTextEditor label="Text" value={b.html ?? ""} onChange={(html) => onChange({ html })} />;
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

function ImageField({ b, onChange, altId }: { b: MailBlock; onChange: Props["onChange"]; altId: string }) {
  const input = React.useRef<HTMLInputElement>(null);
  const upload = useMutation({
    mutationFn: uploadMailImage,
    onSuccess: (imageId) => onChange({ imageId }),
    onError: (err) => toast.error(errorMessage(err, "Could not upload the image.")),
  });
  return (<>
    <div className="flex items-center gap-3">
      {b.imageId && <img src={marketingTemplatesApi.imageUrl(b.imageId)} alt="" className="h-14 w-20 rounded-md border border-glass object-contain" />}
      <Button type="button" size="sm" variant="outline" disabled={upload.isPending} onClick={() => input.current?.click()}>
        <ImagePlus className="mr-1.5 h-4 w-4" /> {upload.isPending ? "Uploading…" : b.imageId ? "Replace image" : "Choose image"}
      </Button>
      <input ref={input} type="file" hidden accept="image/png,image/jpeg,image/gif,image/webp" aria-label="Image file"
        onChange={(e) => { const file = e.target.files?.[0]; e.target.value = ""; if (file) upload.mutate(file); }} />
    </div>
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
