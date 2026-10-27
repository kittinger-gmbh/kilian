import { statSync } from "node:fs";
import { resolve } from "node:path";
import sharp from "sharp";
import { describe, expect, it } from "vitest";

const brandDir = resolve(import.meta.dirname, "../../src/assets/brand");
const logoPath = resolve(brandDir, "kilian-logo-345x80.webp");
const iconPath = resolve(brandDir, "kilian-icon-64.webp");

describe("brand assets", () => {
  it("ships the 2x logo and icon as WebP files", async () => {
    const logo = await sharp(logoPath).metadata();
    const icon = await sharp(iconPath).metadata();

    expect(logo.format).toBe("webp");
    expect(icon.format).toBe("webp");
  });

  it("has exactly 345x80 for the logo and 64x64 for the icon", async () => {
    const logo = await sharp(logoPath).metadata();
    const icon = await sharp(iconPath).metadata();

    expect({ width: logo.width, height: logo.height }).toEqual({ width: 345, height: 80 });
    expect({ width: icon.width, height: icon.height }).toEqual({ width: 64, height: 64 });
  });

  it("keeps the combined size under 50 KB", () => {
    const total = statSync(logoPath).size + statSync(iconPath).size;

    expect(total).toBeLessThan(50 * 1024);
  });
});
