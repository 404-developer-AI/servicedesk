import * as React from "react";
import { useMutation } from "@tanstack/react-query";
import { ImagePlus } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { errorMessage } from "@/lib/http";
import { cn } from "@/lib/utils";
import { marketingTemplatesApi } from "@/lib/marketing-templates-api";
import { ImageLibrary } from "./ImageLibrary";
import { uploadMailImage } from "./mailImage";
import type { AiImage } from "./aiImage";

const MAX_SELECTED = 8;

export function AiImages({ images, onChange }: { images: AiImage[]; onChange: React.Dispatch<React.SetStateAction<AiImage[]>> }) {
  const input = React.useRef<HTMLInputElement>(null);
  const [library, setLibrary] = React.useState(false);
  const selected = images.filter((i) => i.selected).length;
  const add = (imageId: string, alt: string) => onChange((old) => (old.some((i) => i.imageId === imageId) ? old
    : [...old, { key: imageId, fromPage: false, selected: old.filter((i) => i.selected).length < MAX_SELECTED, alt, preview: marketingTemplatesApi.imageUrl(imageId), imageId }]));
  const upload = useMutation({
    mutationFn: async (files: File[]) => { for (const file of files) add(await uploadMailImage(file), file.name); },
    onError: (err) => toast.error(errorMessage(err, "Could not upload the image.")),
  });
  return (
    <div className="space-y-2">
      <p className="text-xs font-medium text-muted-foreground">Images (optional)</p>
      {images.length > 0 && (
        <div role="group" aria-label="Images for the mail" className="grid grid-cols-4 gap-2">
          {images.map((image) => (
            <button key={image.key} type="button" aria-pressed={image.selected} aria-label={image.alt || "Image"} title={image.alt || undefined}
              disabled={!image.selected && selected >= MAX_SELECTED}
              onClick={() => onChange((old) => old.map((i) => (i.key === image.key ? { ...i, selected: !i.selected } : i)))}
              className={cn("rounded-md border p-1 transition-opacity focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring",
                image.selected ? "border-primary bg-primary/10" : "border-glass-strong bg-glass opacity-60 hover:opacity-100")}>
              <img src={image.preview} alt="" className="h-14 w-full object-contain" />
            </button>
          ))}
        </div>
      )}
      <div className="flex flex-wrap gap-2">
        <Button type="button" size="sm" variant="outline" disabled={upload.isPending} onClick={() => input.current?.click()}>
          <ImagePlus className="mr-1.5 h-4 w-4" /> {upload.isPending ? "Uploading…" : "Upload"}
        </Button>
        <Button type="button" size="sm" variant="ghost" onClick={() => setLibrary(true)}>From library</Button>
        <input ref={input} type="file" hidden multiple accept="image/png,image/jpeg,image/gif,image/webp" aria-label="Image files"
          onChange={(e) => { const files = [...(e.target.files ?? [])]; e.target.value = ""; if (files.length > 0) upload.mutate(files); }} />
      </div>
      <p className="text-[11px] text-muted-foreground">
        {images.some((i) => i.fromPage) ? "Click the pictures of the page that the AI may use; only use pictures you have the rights to. " : ""}
        Your logo and matching icons are added without doing anything.
      </p>
      {library && <ImageLibrary onPick={(id) => { add(id, ""); setLibrary(false); }} onClose={() => setLibrary(false)} />}
    </div>
  );
}
