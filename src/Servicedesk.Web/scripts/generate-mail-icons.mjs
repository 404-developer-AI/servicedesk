// Draws the icons of the mail designer as small PNGs, because mail programs
// don't show SVG. Only needed after a change to the list:
//   node scripts/generate-mail-icons.mjs
// Keep the names in step with MarketingIcons.cs and mailIcons.ts.
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { chromium } from "@playwright/test";

const ICONS = [
  "calendar", "clock", "check", "triangle-alert", "shield-check", "info", "phone", "mail", "globe", "server", "wifi", "search",
  "wrench", "users", "file-text", "lock", "cloud", "monitor", "refresh-cw", "message-circle", "map-pin", "gift", "trending-up", "zap",
];
// The two text colours of MarketingColors.ReadableOn.
const COLORS = { light: "#ffffff", dark: "#1f2933" };
const SIZE = 64;

const here = dirname(fileURLToPath(import.meta.url));
const source = join(here, "../node_modules/lucide-react/dist/esm/icons");
const target = join(here, "../../Servicedesk.Infrastructure/Marketing/Icons");
mkdirSync(target, { recursive: true });

const browser = await chromium.launch({ channel: process.env.PW_CHANNEL });
const page = await browser.newPage({ viewport: { width: SIZE, height: SIZE } });
for (const name of ICONS) {
  const file = join(source, `${name}.js`);
  readFileSync(file); // a clear error when lucide renamed an icon
  const { __iconNode: node } = await import(pathToFileURL(file).href);
  const shapes = node.map(([tag, { key: _key, ...attrs }]) =>
    `<${tag} ${Object.entries(attrs).map(([k, v]) => `${k}="${v}"`).join(" ")}/>`).join("");
  for (const [variant, color] of Object.entries(COLORS)) {
    await page.setContent(`<style>*{margin:0}svg{display:block}</style><svg xmlns="http://www.w3.org/2000/svg" width="${SIZE}" height="${SIZE}"
      viewBox="0 0 24 24" fill="none" stroke="${color}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${shapes}</svg>`);
    writeFileSync(join(target, `${name}-${variant}.png`), await page.screenshot({ omitBackground: true }));
  }
}
await browser.close();
