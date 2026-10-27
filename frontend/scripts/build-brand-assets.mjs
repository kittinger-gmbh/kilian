// Derives the 2x WebP brand assets from the master PNGs in assets/logo/.
// Run with: npm run brand:build (the outputs are committed to src/assets/brand/).
import { mkdir } from "node:fs/promises";
import { resolve } from "node:path";
import sharp from "sharp";

const masterDir = resolve(import.meta.dirname, "../../assets/logo");
const outDir = resolve(import.meta.dirname, "../src/assets/brand");

const outputs = [
  {
    input: resolve(masterDir, "kilian-logo.png"),
    output: resolve(outDir, "kilian-logo-345x80.webp"),
    width: 345,
    height: 80,
  },
  {
    input: resolve(masterDir, "kilian-icon.png"),
    output: resolve(outDir, "kilian-icon-64.webp"),
    width: 64,
    height: 64,
  },
];

await mkdir(outDir, { recursive: true });

for (const { input, output, width, height } of outputs) {
  const info = await sharp(input)
    .resize(width, height, { fit: "contain", background: { r: 0, g: 0, b: 0, alpha: 0 } })
    .webp({ quality: 90, alphaQuality: 100, effort: 6 })
    .toFile(output);
  console.log(`${output}: ${info.width}x${info.height}, ${info.size} bytes`);
}
