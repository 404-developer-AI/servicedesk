import { marketingTemplatesApi } from "@/lib/marketing-templates-api";

/// A mail is 600 pixels wide; twice that stays sharp on a phone.
const MAX_WIDTH = 1200;
const BIG_PNG = 400 * 1024;

/// Makes a photo small enough for a mail and uploads it. Every recipient gets
/// the bytes, so this matters more than on a website.
export async function uploadMailImage(file: File): Promise<string> {
  return (await marketingTemplatesApi.uploadImage(await shrinkMailImage(file))).id;
}

export async function shrinkMailImage(file: File): Promise<File> {
  // Redrawing a GIF would stop its animation.
  if (file.type === "image/gif") return file;
  let bitmap: ImageBitmap;
  try {
    bitmap = await createImageBitmap(file);
  } catch {
    return file; // not a picture this browser knows: the server says why
  }
  const scale = Math.min(1, MAX_WIDTH / bitmap.width);
  const canvas = document.createElement("canvas");
  canvas.width = Math.round(bitmap.width * scale);
  canvas.height = Math.round(bitmap.height * scale);
  const ctx = canvas.getContext("2d");
  if (!ctx) return file;
  ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();

  // PNG and WebP may be transparent; a large one is nearly always a photo.
  let blob = file.type === "image/jpeg" ? null : await toBlob(canvas, "image/png");
  if (!blob || blob.size > BIG_PNG) {
    ctx.globalCompositeOperation = "destination-over";
    ctx.fillStyle = "#ffffff";
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    blob = await toBlob(canvas, "image/jpeg");
  }
  const mailType = file.type === "image/jpeg" || file.type === "image/png";
  if (!blob || (mailType && scale === 1 && blob.size >= file.size)) return file;
  const name = file.name.replace(/\.[^.]+$/, "") + (blob.type === "image/png" ? ".png" : ".jpg");
  return new File([blob], name, { type: blob.type });
}

function toBlob(canvas: HTMLCanvasElement, type: string): Promise<Blob | null> {
  return new Promise((resolve) => canvas.toBlob(resolve, type, 0.82));
}
