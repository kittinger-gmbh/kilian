/** One recognised barcode. */
export interface DetectedCode {
  rawValue: string;
  format: string;
}

/** The part of the Shape Detection API the scanner uses; the native and the ponyfill detector both fit it. */
export interface Detector {
  detect(source: CanvasImageSource): Promise<DetectedCode[]>;
}

/** The ponyfill could not be loaded (offline, blocked, a failed chunk fetch). */
export class DetectorLoadError extends Error {
  readonly code = "detector-load-failed";
  constructor(options?: { cause?: unknown }) {
    super("The barcode detector could not be loaded.", options);
    this.name = "DetectorLoadError";
  }
}

/** Only these formats are read (research R17); the recognisers validate the check digit. */
const FORMATS = ["ean_13", "ean_8", "upc_a"];

interface DetectorConstructor {
  new (options: { formats: string[] }): Detector;
  getSupportedFormats(): Promise<string[]>;
}

let cached: Promise<Detector> | null = null;

async function nativeDetector(): Promise<Detector | null> {
  const Native = (globalThis as { BarcodeDetector?: DetectorConstructor }).BarcodeDetector;
  if (!Native) {
    return null;
  }
  try {
    const supported = await Native.getSupportedFormats();
    if (FORMATS.every((format) => supported.includes(format))) {
      return new Native({ formats: FORMATS });
    }
  } catch {
    // An unusable native detector falls back to the ponyfill.
  }
  return null;
}

async function ponyfillDetector(): Promise<Detector> {
  try {
    // Loaded only when the camera opens, so the main bundle and hand-scanner users never pay for it.
    const [{ BarcodeDetector, setZXingModuleOverrides }, { default: wasmUrl }] = await Promise.all([
      import("barcode-detector/ponyfill"),
      // Bundled as an asset: the WebAssembly comes from this origin, not from the library's CDN default.
      import("zxing-wasm/reader/zxing_reader.wasm?url"),
    ]);
    setZXingModuleOverrides({
      locateFile: (path: string, prefix: string) =>
        path.endsWith(".wasm") ? wasmUrl : prefix + path,
    });
    return new BarcodeDetector({ formats: FORMATS as never }) as Detector;
  } catch (error) {
    throw new DetectorLoadError({ cause: error });
  }
}

/** The recogniser for EAN-13, EAN-8 and UPC-A: the browser's own where it has them, otherwise the ponyfill. Cached. */
export function loadDetector(): Promise<Detector> {
  if (!cached) {
    cached = (async () => (await nativeDetector()) ?? (await ponyfillDetector()))().catch(
      (error: unknown) => {
        cached = null;
        throw error;
      },
    );
  }
  return cached;
}
