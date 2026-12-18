import { useQuery } from "@tanstack/react-query";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { errorMessage } from "@/lib/http";
import { marketingTemplateKeys, marketingTemplatesApi } from "@/lib/marketing-templates-api";

/// Images that were uploaded for a mail before, newest first.
export function ImageLibrary({ onPick, onClose }: { onPick: (imageId: string) => void; onClose: () => void }) {
  const images = useQuery({ queryKey: marketingTemplateKeys.images(), queryFn: marketingTemplatesApi.images, staleTime: 0 });
  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose(); }}>
      <DialogContent className="flex max-h-[80vh] max-w-3xl flex-col">
        <DialogHeader>
          <DialogTitle>Image library</DialogTitle>
          <DialogDescription>Images that you or a colleague used in a mail before.</DialogDescription>
        </DialogHeader>
        {images.isError ? <p className="text-sm text-destructive">{errorMessage(images.error, "Could not load the images.")}</p>
          : images.isPending ? <p className="text-sm text-muted-foreground">Loading…</p>
            : images.data.length === 0 ? <p className="text-sm text-muted-foreground">No images yet. Every image you upload for a mail appears here.</p>
              : (
                <ul className="grid min-h-0 grid-cols-2 gap-3 overflow-auto sm:grid-cols-4">
                  {images.data.map((i) => (
                    <li key={i.id}>
                      <button type="button" onClick={() => onPick(i.id)} title={i.fileName}
                        className="w-full rounded-md border border-glass-strong bg-glass p-1.5 text-left hover:bg-glass-hover focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring">
                        <img src={marketingTemplatesApi.imageUrl(i.id)} alt="" loading="lazy" className="h-24 w-full object-contain" />
                        <span className="mt-1 block truncate text-[11px] text-muted-foreground">{i.fileName}</span>
                      </button>
                    </li>
                  ))}
                </ul>
              )}
      </DialogContent>
    </Dialog>
  );
}
