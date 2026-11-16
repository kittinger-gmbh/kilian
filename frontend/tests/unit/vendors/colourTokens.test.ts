import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const read = (rel: string) =>
  readFileSync(resolve(import.meta.dirname, "../../../src", rel), "utf8");
const tokens = read("styles/tokens.css");

type Rgb = [number, number, number];

function colour(name: string, depth = 0): Rgb {
  const m = new RegExp(`--${name}:\\s*([^;]+);`).exec(tokens);
  if (!m || depth > 5) throw new Error(`token ${name} missing`);
  const value = m[1]!.trim();
  const ref = /^var\(--([\w-]+)\)/.exec(value);
  if (ref) return colour(ref[1]!, depth + 1);
  const rgb = /^rgb\((\d+),\s*(\d+),\s*(\d+)\)/.exec(value);
  if (!rgb) throw new Error(`token ${name} is not an opaque rgb colour: ${value}`);
  return [Number(rgb[1]), Number(rgb[2]), Number(rgb[3])];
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
  it("white on the filled green confirm button (and its hover) meets AA text contrast", () => {
    const white = colour("color-on-brand");
    expect(contrast(white, colour("color-success"))).toBeGreaterThanOrEqual(4.5);
    expect(contrast(white, colour("color-success-hover"))).toBeGreaterThanOrEqual(4.5);
  });

  it("the rust deactivate icon passes on its hover tint and the page background", () => {
    const rust = colour("color-brand");
    expect(contrast(rust, colour("color-brand-bg"))).toBeGreaterThanOrEqual(4.5);
    expect(contrast(rust, colour("color-bg"))).toBeGreaterThanOrEqual(4.5);
  });

  it("deactivate uses exactly the accent rust token, add is a primary (accent) button", () => {
    expect(read("components/RowActionButton.module.css")).toMatch(
      /data-tone="accent"\]\s*\{\s*--tone: var\(--color-brand\);/,
    );
    expect(read("components/ListToolbar.module.css")).toMatch(
      /\.addButton\s*\{[^}]*composes:\s*button primary(?: iconOnly)? from "\.\/Button\.module\.css";/,
    );
    expect(read("components/ListToolbar.module.css")).not.toMatch(/color-success/);
    expect(read("components/Button.module.css")).toMatch(
      /\.primary\s*\{[^}]*background: var\(--color-brand\);/,
    );
  });

  it("the confirm button of a dialog is primary, filled red or filled green by its tone", () => {
    const css = read("components/ConfirmDialog.module.css");
    expect(css).toMatch(/\.accent\s*\{[^}]*composes:\s*button primary from/);
    expect(css).toMatch(/\.danger\s*\{[^}]*composes:\s*button dangerFilled from/);
    expect(css).toMatch(/\.success\s*\{[^}]*composes:\s*button successFilled from/);
    expect(css).toMatch(/\.cancel\s*\{[^}]*composes:\s*button secondary from/);
    const button = read("components/Button.module.css");
    expect(button).toMatch(/\.successFilled\s*\{[^}]*background: var\(--color-success\);/);
    expect(button).toMatch(/\.dangerFilled\s*\{[^}]*background: var\(--color-danger\);/);
  });

  it("the movement editor's finalize button is primary, not green", () => {
    expect(read("sections/stock/MovementEditorPage.module.css")).not.toMatch(/color-success/);
  });
});

describe("design system colour pairs", () => {
  const surfaces = ["color-bg", "color-surface", "color-row-alt"];
  const tones = [
    "color-text",
    "color-text-muted",
    "color-brand",
    "color-info",
    "color-success",
    "color-warning",
    "color-danger",
  ];

  for (const tone of tones) {
    for (const surface of surfaces) {
      it(`${tone} on ${surface} >= 4.5`, () => {
        expect(contrast(colour(tone), colour(surface))).toBeGreaterThanOrEqual(4.5);
      });
    }
  }

  for (const tone of ["color-text", "color-text-muted"]) {
    it(`${tone} on color-surface-sunken >= 4.5`, () => {
      expect(contrast(colour(tone), colour("color-surface-sunken"))).toBeGreaterThanOrEqual(4.5);
    });
  }

  for (const tone of ["brand", "info", "success", "warning", "danger"]) {
    it(`color-${tone} on color-${tone}-bg >= 4.5`, () => {
      expect(contrast(colour(`color-${tone}`), colour(`color-${tone}-bg`))).toBeGreaterThanOrEqual(
        4.5,
      );
    });
  }

  for (const fill of [
    "color-brand",
    "color-brand-hover",
    "color-brand-active",
    "color-success",
    "color-success-hover",
    "color-danger",
    "color-danger-hover",
  ]) {
    it(`color-on-brand on ${fill} >= 4.5`, () => {
      expect(contrast(colour("color-on-brand"), colour(fill))).toBeGreaterThanOrEqual(4.5);
    });
  }

  for (const surface of ["color-bg", "color-surface", "color-surface-sunken"]) {
    it(`color-border-control on ${surface} >= 3`, () => {
      expect(contrast(colour("color-border-control"), colour(surface))).toBeGreaterThanOrEqual(3);
    });
  }
});
