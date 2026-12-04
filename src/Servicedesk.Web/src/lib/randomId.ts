/// Client-side ids (form field/option ids, upload placeholders, idempotency
/// keys) from the browser CSPRNG — never Math.random. `crypto.randomUUID`
/// only exists in secure contexts, so plain-HTTP dev hosts fall back to a
/// v4 UUID built from `getRandomValues`.
export function randomId(): string {
  if (typeof crypto.randomUUID === "function") return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = Array.from(b, (x) => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

/// Short random hex id (2 chars per byte), e.g. form option ids.
export function randomHex(bytes = 4): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(bytes)), (x) => x.toString(16).padStart(2, "0")).join("");
}
