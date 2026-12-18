import { uploadMailImage } from "./mailImage";

/// An image the AI may use. One from the page is stored only once it is used.
export interface AiImage {
  key: string;
  fromPage: boolean;
  selected: boolean;
  alt: string;
  preview: string;
  imageId?: string;
}

/// The ids of the chosen images; pictures of the page are uploaded first.
export async function imageIdsOf(images: AiImage[], onChange: (update: (old: AiImage[]) => AiImage[]) => void): Promise<string[]> {
  const ids: string[] = [];
  for (const image of images.filter((i) => i.selected)) {
    let id = image.imageId;
    if (!id) {
      id = await uploadMailImage(toFile(image.preview, image.alt));
      onChange((old) => old.map((i) => (i.preview === image.preview ? { ...i, imageId: id } : i)));
    }
    ids.push(id);
  }
  return ids;
}

/// Not with fetch(): the content security policy has no data: for that.
export function toFile(dataUrl: string, alt: string): File {
  const [head, data] = dataUrl.split(",", 2);
  const type = /^data:([^;]+)/.exec(head)?.[1] ?? "image/png";
  const bytes = Uint8Array.from(atob(data), (c) => c.charCodeAt(0));
  const name = alt.replace(/[^\p{L}\p{N} -]/gu, "").trim().slice(0, 60) || "web-image";
  return new File([bytes], `${name}.${type.split("/")[1].replace("jpeg", "jpg")}`, { type });
}
