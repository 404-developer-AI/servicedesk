import * as React from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ImagePlus } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { errorMessage } from "@/lib/http";
import { MARKETING_KEY, marketingApi } from "@/lib/marketing-api";
import { settingsApi } from "@/lib/settings-api";
import { shrinkMailImage } from "@/pages/marketing/designer/mailImage";

const KEY = "Marketing.BrandLogoImageId";
const queryKey = ["settings", "list", "Marketing"] as const;

/// The logo at the top of new marketing mails.
export function MarketingLogoSetting() {
  const qc = useQueryClient();
  const input = React.useRef<HTMLInputElement>(null);
  const settings = useQuery({ queryKey, queryFn: () => settingsApi.list("Marketing") });
  const imageId = settings.data?.find((s) => s.key === KEY)?.value ?? "";
  const done = (message: string) => {
    void qc.invalidateQueries({ queryKey });
    void qc.invalidateQueries({ queryKey: MARKETING_KEY });
    toast.success(message);
  };
  const upload = useMutation({
    mutationFn: async (file: File) => marketingApi.uploadLogo(await shrinkMailImage(file)),
    onSuccess: () => done("Logo saved. New mails start with it."),
    onError: (err) => toast.error(errorMessage(err, "Could not upload the logo.")),
  });
  const remove = useMutation({
    mutationFn: () => settingsApi.update(KEY, ""),
    onSuccess: () => done("Logo removed. Mails that already have it keep it."),
    onError: (err) => toast.error(errorMessage(err, "Could not remove the logo.")),
  });
  const busy = upload.isPending || remove.isPending;
  return (
    <div className="flex flex-wrap items-center gap-2 px-5">
      {imageId && <img key={imageId} src={`${marketingApi.logoUrl}?v=${imageId}`} alt="Marketing logo" className="h-10 max-w-48 rounded-md border border-glass bg-glass object-contain p-1" />}
      <Button type="button" variant="outline" disabled={busy || settings.isPending} onClick={() => input.current?.click()}>
        <ImagePlus className="mr-1.5 h-4 w-4" /> {upload.isPending ? "Uploading…" : imageId ? "Replace marketing logo" : "Upload marketing logo"}
      </Button>
      {imageId && <Button type="button" variant="ghost" disabled={busy} onClick={() => remove.mutate()}>Remove</Button>}
      <input ref={input} type="file" hidden accept="image/png,image/jpeg,image/gif,image/webp" aria-label="Logo file"
        onChange={(e) => { const file = e.target.files?.[0]; e.target.value = ""; if (file) upload.mutate(file); }} />
      <span className="text-xs text-muted-foreground">Shown at the top of new mails, also those the AI makes. A wide PNG works best.</span>
    </div>
  );
}
