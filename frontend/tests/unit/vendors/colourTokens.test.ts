import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const read = (rel: string) =>
  readFileSync(resolve(import.meta.dirname, "../../../src", rel), "utf8");
const tokens = read("styles/tokens.css");

function colour(name: string): [number, number, number] {
  const m = new RegExp(`--${name}:\\s*rgb\\((\\d+),\\s*(\\d+),\\s*(\\d+)\\)`).exec(tokens);
  if (!m) throw new Error(`token ${name} missing`);
  return [Number(m[1]), Number(m[2]), Number(m[3])];
}

function luminance([r, g, b]: [number, number, number]) {
  const f = (v: number) => {
    const c = v / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
}

function contrast(a: [number, number, number], b: [number, number, number]) {
  const [la, lb] = [luminance(a), luminance(b)];
  return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
}

describe("vendor page colours", () => {
  it("white on the filled green add button (and its hover) meets AA text contrast", () => {
    const white = colour("color-on-brand");
    expect(contrast(white, colour("color-success"))).toBeGreaterThanOrEqual(4.5);
    expect(contrast(white, colour("color-success-hover"))).toBeGreaterThanOrEqual(4.5);
  });

  it("the rust deactivate icon passes on its hover tint and the page background", () => {
    const rust = colour("color-brand");
    expect(contrast(rust, colour("color-brand-bg"))).toBeGreaterThanOrEqual(4.5);
    expect(contrast(rust, colour("color-bg"))).toBeGreaterThanOrEqual(4.5);
  });

  it("deactivate uses exactly the accent rust token, add uses the success token", () => {
    expect(read("sections/admin/vendors/RowActionButton.module.css")).toMatch(
      /data-tone="accent"\]\s*\{\s*--tone: var\(--color-brand\);/,
    );
    expect(read("sections/admin/vendors/DeleteVendorDialog.module.css")).toMatch(
      /button\.deactivate\s*\{\s*border-color: var\(--color-brand\);\s*background: var\(--color-brand\);/,
    );
    expect(read("sections/admin/vendors/VendorsPage.module.css")).toMatch(
      /\.addButton\s*\{[^}]*background: var\(--color-success\);/,
    );
  });
});
