/** Printer limits for the receipt logo: 576 dots wide, 200 dots high (72 × 25 mm). */
export const LOGO_MAX_WIDTH = 576;
export const LOGO_MAX_HEIGHT = 200;
export const LOGO_MAX_BYTES = 2 * 1024 * 1024;
export const LOGO_ACCEPTED_TYPES = ["image/png", "image/jpeg", "image/svg+xml"];

export type PbmOptions = { threshold: number; dither: boolean };
export type PbmImage = { width: number; height: number; pbm: Uint8Array };
type LogoSource = ImageBitmap | HTMLImageElement | HTMLCanvasElement;

/** Scales down proportionally into the box (rounding down, at least 1 px per side); never upscales. */
export function fitSize(
  width: number,
  height: number,
  maxWidth = LOGO_MAX_WIDTH,
  maxHeight = LOGO_MAX_HEIGHT,
): { width: number; height: number } {
  const scale = Math.min(1, maxWidth / width, maxHeight / height);
  return {
    width: Math.min(maxWidth, Math.max(1, Math.floor(width * scale))),
    height: Math.min(maxHeight, Math.max(1, Math.floor(height * scale))),
  };
}

/** Binary PBM (P4) from RGBA pixels: alpha over white, luminance threshold, optional Floyd–Steinberg. */
export function pixelsToPbm(
  rgba: Uint8ClampedArray,
  width: number,
  height: number,
  options: PbmOptions,
): Uint8Array {
  const lum = new Float64Array(width * height);
  for (let i = 0; i < lum.length; i += 1) {
    const a = (rgba[i * 4 + 3] ?? 255) / 255;
    const r = (rgba[i * 4] ?? 0) * a + 255 * (1 - a);
    const g = (rgba[i * 4 + 1] ?? 0) * a + 255 * (1 - a);
    const b = (rgba[i * 4 + 2] ?? 0) * a + 255 * (1 - a);
    lum[i] = 0.299 * r + 0.587 * g + 0.114 * b;
  }

  const header = new TextEncoder().encode(`P4\n${width} ${height}\n`);
  const bytesPerRow = Math.ceil(width / 8);
  const out = new Uint8Array(header.length + bytesPerRow * height);
  out.set(header, 0);

  const spread = (x: number, y: number, amount: number) => {
    if (x < 0 || x >= width || y >= height) return;
    lum[y * width + x] = (lum[y * width + x] ?? 0) + amount;
  };

  for (let y = 0; y < height; y += 1) {
    for (let x = 0; x < width; x += 1) {
      const old = lum[y * width + x] ?? 255;
      const black = old < options.threshold;
      if (black) {
        const index = header.length + y * bytesPerRow + (x >> 3);
        out[index] = (out[index] ?? 0) | (0x80 >> (x & 7));
      }
      if (options.dither) {
        const error = old - (black ? 0 : 255);
        spread(x + 1, y, (error * 7) / 16);
        spread(x - 1, y + 1, (error * 3) / 16);
        spread(x, y + 1, (error * 5) / 16);
        spread(x + 1, y + 1, error / 16);
      }
    }
  }
  return out;
}

/** PNG and JPEG via createImageBitmap, SVG via an image element (not every browser decodes SVG bitmaps). */
export async function fileToSource(file: File): Promise<ImageBitmap | HTMLImageElement> {
  if (file.type !== "image/svg+xml") return createImageBitmap(file);

  const url = URL.createObjectURL(file);
  try {
    return await new Promise<HTMLImageElement>((resolve, reject) => {
      const image = new Image();
      image.addEventListener("load", () => resolve(image));
      image.addEventListener("error", () =>
        reject(new Error("Das Bild konnte nicht gelesen werden.")),
      );
      image.src = url;
    });
  } finally {
    URL.revokeObjectURL(url);
  }
}

function naturalSize(source: LogoSource): { width: number; height: number } {
  if (typeof HTMLImageElement !== "undefined" && source instanceof HTMLImageElement) {
    return { width: source.naturalWidth, height: source.naturalHeight };
  }
  return { width: source.width, height: source.height };
}

/** Draws the source on a white canvas at the fitted size and converts it to P4 bytes. */
export async function logoToPbm(source: LogoSource, options: PbmOptions): Promise<PbmImage> {
  const natural = naturalSize(source);
  const { width, height } = fitSize(natural.width, natural.height);
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext("2d", { willReadFrequently: true });
  if (!ctx) throw new Error("Canvas wird nicht unterstützt.");
  ctx.fillStyle = "#fff";
  ctx.fillRect(0, 0, width, height);
  ctx.drawImage(source, 0, 0, width, height);
  const { data } = ctx.getImageData(0, 0, width, height);
  // The canvas was filled white before drawing, so the pixels are already composited: read them as opaque.
  for (let i = 3; i < data.length; i += 4) data[i] = 255;
  return { width, height, pbm: pixelsToPbm(data, width, height, options) };
}
