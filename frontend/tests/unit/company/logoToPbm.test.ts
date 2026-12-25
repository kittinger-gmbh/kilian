// Red until T028 (feature 012, US4, research R15). Contract for the implementation, as these tests define it:
//   Module: frontend/src/sections/admin/company/logoToPbm.ts
//
//   Constants:
//     LOGO_MAX_WIDTH = 576, LOGO_MAX_HEIGHT = 200, LOGO_MAX_BYTES = 2 * 1024 * 1024
//     LOGO_ACCEPTED_TYPES = ["image/png", "image/jpeg", "image/svg+xml"]
//
//   fitSize(width, height, maxWidth = 576, maxHeight = 200): { width: number; height: number }
//     Pure. Scales down proportionally to fit inside the box, rounding down, at least 1 px per side.
//     Never upscales: a source that already fits keeps its size.
//
//   pixelsToPbm(rgba: Uint8ClampedArray, width: number, height: number, options: PbmOptions): Uint8Array
//     Pure. Returns binary PBM (P4) bytes: "P4\n{width} {height}\n" followed by rows packed MSB first, each row padded
//     to whole bytes. A set bit is black. Each pixel is composited over white first (alpha), then its luminance
//     0.299 R + 0.587 G + 0.114 B is compared with options.threshold (0..255): luminance below the threshold is black.
//     With dither = true, Floyd–Steinberg error diffusion (7/16, 3/16, 5/16, 1/16) runs over the luminance values
//     before the comparison; with dither = false every pixel is a hard threshold.
//
//   export type PbmOptions = { threshold: number; dither: boolean }
//   export type PbmImage = { width: number; height: number; pbm: Uint8Array }
//
//   fileToSource(file: File): Promise<ImageBitmap | HTMLImageElement>
//     Raster files (PNG, JPEG) go through createImageBitmap(file). SVG files go through an HTMLImageElement loaded
//     from an object URL (URL.createObjectURL), because createImageBitmap does not accept SVG in all browsers.
//
//   logoToPbm(source: ImageBitmap | HTMLImageElement | HTMLCanvasElement, options: PbmOptions): Promise<PbmImage>
//     Fits the source's natural size into 576 × 200 with fitSize, draws it on a white canvas of that size with
//     canvas.getContext("2d") and drawImage(source, 0, 0, width, height), reads the pixels and calls pixelsToPbm.
//     Returns the target size and the P4 bytes; the 1:1 preview in the dialog uses the same result.
//
// jsdom has no canvas: the canvas context is stubbed in these tests, and the image element load is simulated.

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  LOGO_MAX_HEIGHT,
  LOGO_MAX_WIDTH,
  fileToSource,
  fitSize,
  logoToPbm,
  pixelsToPbm,
} from "../../../src/sections/admin/company/logoToPbm";

const header = (width: number, height: number) => [
  ...new TextEncoder().encode(`P4\n${width} ${height}\n`),
];

/** RGBA pixels from gray levels (fully opaque). */
function gray(levels: number[]): Uint8ClampedArray {
  const data = new Uint8ClampedArray(levels.length * 4);
  levels.forEach((level, index) => {
    data.set([level, level, level, 255], index * 4);
  });
  return data;
}

/** Share of black pixels in the packed rows. */
function blackShare(pbm: Uint8Array, width: number, height: number): number {
  const headerLength = header(width, height).length;
  const bytesPerRow = Math.ceil(width / 8);
  let black = 0;
  for (let row = 0; row < height; row += 1) {
    for (let x = 0; x < width; x += 1) {
      const byte = pbm[headerLength + row * bytesPerRow + (x >> 3)] ?? 0;
      if (byte & (0x80 >> (x & 7))) black += 1;
    }
  }
  return black / (width * height);
}

describe("fitSize", () => {
  it("exposes the 576 × 200 limits of the printer", () => {
    expect(LOGO_MAX_WIDTH).toBe(576);
    expect(LOGO_MAX_HEIGHT).toBe(200);
  });

  it("keeps a wide logo inside 576 × 200 with its proportions", () => {
    expect(fitSize(1152, 400, 576, 200)).toEqual({ width: 576, height: 200 });
  });

  it("is limited by the width when the height still fits", () => {
    // 3000 × 1000 scaled by 0.192 gives 576 × 192; the height limit is not reached.
    expect(fitSize(3000, 1000, 576, 200)).toEqual({ width: 576, height: 192 });
  });

  it("is limited by the height for a portrait logo", () => {
    expect(fitSize(1000, 2000, 576, 200)).toEqual({ width: 100, height: 200 });
  });

  it("does not upscale a logo that already fits", () => {
    expect(fitSize(100, 50, 576, 200)).toEqual({ width: 100, height: 50 });
    expect(fitSize(576, 200, 576, 200)).toEqual({ width: 576, height: 200 });
  });

  it("keeps at least one pixel per side", () => {
    expect(fitSize(1, 5000, 576, 200)).toEqual({ width: 1, height: 200 });
  });

  it("uses the 576 × 200 box by default", () => {
    expect(fitSize(1152, 400)).toEqual({ width: 576, height: 200 });
  });
});

describe("pixelsToPbm", () => {
  it("writes exact P4 bytes for a 3 × 2 fixture", () => {
    // Row 0: black, white, black  -> 1 0 1 -> 1010 0000 = 0xA0
    // Row 1: white, black, white  -> 0 1 0 -> 0100 0000 = 0x40
    const rgba = gray([0, 255, 0, 255, 0, 255]);

    const pbm = pixelsToPbm(rgba, 3, 2, { threshold: 128, dither: false });

    expect(Array.from(pbm)).toEqual([...header(3, 2), 0xa0, 0x40]);
  });

  it("pads every row to whole bytes", () => {
    const rgba = gray(new Array<number>(9).fill(0));

    const pbm = pixelsToPbm(rgba, 9, 1, { threshold: 128, dither: false });

    // Nine black pixels: 1111 1111, then 1000 0000 for the ninth pixel and padding.
    expect(Array.from(pbm)).toEqual([...header(9, 1), 0xff, 0x80]);
  });

  it("treats luminance below the threshold as black and at or above it as white", () => {
    const rgba = gray([100, 180]);

    expect(Array.from(pixelsToPbm(rgba, 2, 1, { threshold: 150, dither: false }))).toEqual([
      ...header(2, 1),
      0x80,
    ]);
    expect(Array.from(pixelsToPbm(rgba, 2, 1, { threshold: 50, dither: false }))).toEqual([
      ...header(2, 1),
      0x00,
    ]);
    expect(Array.from(pixelsToPbm(rgba, 2, 1, { threshold: 200, dither: false }))).toEqual([
      ...header(2, 1),
      0xc0,
    ]);
  });

  it("composites transparent pixels over white", () => {
    // Black with alpha 0 is white on the page.
    const rgba = new Uint8ClampedArray([0, 0, 0, 0]);

    expect(Array.from(pixelsToPbm(rgba, 1, 1, { threshold: 128, dither: false }))).toEqual([
      ...header(1, 1),
      0x00,
    ]);
  });

  it("uses a hard threshold without dithering", () => {
    // Gray 130 is above the threshold 128 everywhere: no black pixel at all.
    const rgba = gray(new Array<number>(16).fill(130));

    const pbm = pixelsToPbm(rgba, 16, 1, { threshold: 128, dither: false });

    expect(Array.from(pbm)).toEqual([...header(16, 1), 0x00, 0x00]);
  });

  it("diffuses the error with Floyd–Steinberg when dithering is on", () => {
    // One row of four gray-130 pixels. Error diffusion (7/16 to the right, only one row here) gives
    // white, black, white, black: 0101 0000 = 0x50.
    const rgba = gray([130, 130, 130, 130]);

    const pbm = pixelsToPbm(rgba, 4, 1, { threshold: 128, dither: true });

    expect(Array.from(pbm)).toEqual([...header(4, 1), 0x50]);
  });

  it("keeps the average darkness of a light gray when dithering is on", () => {
    // Gray 200 is about 22 % black. Without dithering it is all white; with dithering it is close to that share.
    const rgba = gray(new Array<number>(16 * 16).fill(200));

    const off = pixelsToPbm(rgba, 16, 16, { threshold: 128, dither: false });
    const on = pixelsToPbm(rgba, 16, 16, { threshold: 128, dither: true });

    expect(blackShare(off, 16, 16)).toBe(0);
    expect(blackShare(on, 16, 16)).toBeGreaterThan(0.1);
    expect(blackShare(on, 16, 16)).toBeLessThan(0.35);
  });
});

describe("fileToSource and logoToPbm", () => {
  const originalSrc = Object.getOwnPropertyDescriptor(HTMLImageElement.prototype, "src");

  beforeEach(() => {
    vi.stubGlobal(
      "createImageBitmap",
      vi.fn(async () => ({ width: 3, height: 2, close: () => {} })),
    );
    vi.spyOn(URL, "createObjectURL").mockReturnValue("blob:logo");
    vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
    // jsdom does not load images: report a 1152 × 400 natural size and fire load asynchronously.
    Object.defineProperty(HTMLImageElement.prototype, "src", {
      configurable: true,
      get(this: HTMLImageElement) {
        return this.getAttribute("src") ?? "";
      },
      set(this: HTMLImageElement, value: string) {
        this.setAttribute("src", value);
        Object.defineProperty(this, "naturalWidth", { configurable: true, value: 1152 });
        Object.defineProperty(this, "naturalHeight", { configurable: true, value: 400 });
        queueMicrotask(() => this.dispatchEvent(new Event("load")));
      },
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    if (originalSrc) Object.defineProperty(HTMLImageElement.prototype, "src", originalSrc);
  });

  it("sends a PNG through createImageBitmap", async () => {
    const png = new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], "logo.png", {
      type: "image/png",
    });

    await fileToSource(png);

    expect(globalThis.createImageBitmap).toHaveBeenCalledWith(png);
  });

  it("sends an SVG through an image element and not through createImageBitmap", async () => {
    const svg = new File(
      ["<svg xmlns='http://www.w3.org/2000/svg' width='1152' height='400'/>"],
      "logo.svg",
      {
        type: "image/svg+xml",
      },
    );

    const source = await fileToSource(svg);

    expect(source).toBeInstanceOf(HTMLImageElement);
    expect(URL.createObjectURL).toHaveBeenCalledWith(svg);
    expect(globalThis.createImageBitmap).not.toHaveBeenCalled();
  });

  it("scales an SVG image to 576 × 200 before reading its pixels", async () => {
    const svg = new File(["<svg xmlns='http://www.w3.org/2000/svg'/>"], "logo.svg", {
      type: "image/svg+xml",
    });
    const source = await fileToSource(svg);

    const drawn: unknown[] = [];
    const ctx = {
      fillStyle: "",
      fillRect: vi.fn(),
      drawImage: vi.fn((...args: unknown[]) => {
        drawn.push(...args);
      }),
      getImageData: vi.fn((_x: number, _y: number, w: number, h: number) => ({
        data: new Uint8ClampedArray(w * h * 4).fill(255),
        width: w,
        height: h,
      })),
    };
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(
      ctx as unknown as CanvasRenderingContext2D,
    );

    const result = await logoToPbm(source, { threshold: 128, dither: false });

    expect(drawn[0]).toBe(source);
    expect(drawn.slice(1)).toEqual([0, 0, 576, 200]);
    expect(result.width).toBe(576);
    expect(result.height).toBe(200);
    expect(Array.from(result.pbm.slice(0, 11))).toEqual(header(576, 200));
    expect(result.pbm.length).toBe(11 + 72 * 200);
  });

  it("returns the P4 bytes of a canvas source with the fitted size", async () => {
    const canvas = document.createElement("canvas");
    canvas.width = 1152;
    canvas.height = 400;
    const ctx = {
      fillStyle: "",
      fillRect: vi.fn(),
      drawImage: vi.fn(),
      getImageData: vi.fn((_x: number, _y: number, w: number, h: number) => ({
        data: new Uint8ClampedArray(w * h * 4).fill(0),
      })),
    };
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(
      ctx as unknown as CanvasRenderingContext2D,
    );

    const result = await logoToPbm(canvas, { threshold: 128, dither: false });

    expect(ctx.drawImage).toHaveBeenCalledWith(canvas, 0, 0, 576, 200);
    expect(result).toMatchObject({ width: 576, height: 200 });
    // All pixels are black: every data bit of every row is set.
    expect(result.pbm[result.pbm.length - 1]).toBe(0xff);
  });
});
