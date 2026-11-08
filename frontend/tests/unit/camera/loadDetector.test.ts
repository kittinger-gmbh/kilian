// Red until T080 (feature 007, US7, research R17). Contract for the implementation, as these tests define it:
//   - Module: frontend/src/components/camera/loadDetector.ts
//   - export function loadDetector(): Promise<Detector>
//       where Detector = { detect(source: CanvasImageSource): Promise<{ rawValue: string; format: string }[]> }
//   - export class DetectorLoadError extends Error (code "detector-load-failed"), rejected when the ponyfill cannot be
//     imported.
//   - Native path: when `globalThis.BarcodeDetector` exists and `BarcodeDetector.getSupportedFormats()` contains
//     "ean_13", "ean_8" and "upc_a", it is constructed with { formats: ["ean_13", "ean_8", "upc_a"] } and the ponyfill
//     is not imported.
//   - Otherwise the ponyfill is loaded with a dynamic import("barcode-detector/ponyfill"); its
//     setZXingModuleOverrides({ locateFile }) is called so that the zxing wasm resolves to the bundled Vite asset URL
//     (a `?url` import), and the ponyfill BarcodeDetector is constructed with the same three formats.
//   - The result of loadDetector is cached: a second call does not import or construct again.

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const ponyfill = vi.hoisted(() => {
  const state = {
    failImport: false,
    constructed: [] as unknown[],
    setZXingModuleOverrides: vi.fn(),
    getSupportedFormats: vi.fn(async () => ["ean_13", "ean_8", "upc_a", "qr_code"]),
  };
  class PonyBarcodeDetector {
    static getSupportedFormats = state.getSupportedFormats;
    constructor(options: unknown) {
      state.constructed.push(options);
    }
    async detect(): Promise<{ rawValue: string; format: string }[]> {
      return [{ rawValue: "4006381333931", format: "ean_13" }];
    }
  }
  return { state, PonyBarcodeDetector };
});

vi.mock("barcode-detector/ponyfill", () => {
  if (ponyfill.state.failImport) throw new Error("Failed to fetch dynamically imported module");
  return {
    BarcodeDetector: ponyfill.PonyBarcodeDetector,
    setZXingModuleOverrides: ponyfill.state.setZXingModuleOverrides,
  };
});

const THREE_FORMATS = ["ean_13", "ean_8", "upc_a"];

/** A fresh copy of the module, so that its cache starts empty for every test. */
async function importLoader() {
  vi.resetModules();
  return import("../../../src/components/camera/loadDetector");
}

class NativeDetector {
  static supported: string[] = [];
  static getSupportedFormats = vi.fn(async () => NativeDetector.supported);
  options: unknown;
  constructor(options: unknown) {
    this.options = options;
    nativeConstructed.push(options);
  }
  async detect(): Promise<{ rawValue: string; format: string }[]> {
    return [];
  }
}
const nativeConstructed: unknown[] = [];

beforeEach(() => {
  ponyfill.state.failImport = false;
  ponyfill.state.constructed.length = 0;
  ponyfill.state.setZXingModuleOverrides.mockClear();
  nativeConstructed.length = 0;
  NativeDetector.supported = [];
  NativeDetector.getSupportedFormats.mockClear();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("loadDetector", () => {
  it("uses the native BarcodeDetector when it supports the three formats", async () => {
    NativeDetector.supported = ["ean_13", "ean_8", "upc_a", "qr_code"];
    vi.stubGlobal("BarcodeDetector", NativeDetector);
    const { loadDetector } = await importLoader();

    const detector = await loadDetector();

    expect(NativeDetector.getSupportedFormats).toHaveBeenCalled();
    expect(nativeConstructed).toEqual([{ formats: THREE_FORMATS }]);
    expect(ponyfill.state.constructed).toHaveLength(0);
    expect(detector.detect).toBeTypeOf("function");
  });

  it("loads the ponyfill when the native detector lacks one of the three formats", async () => {
    NativeDetector.supported = ["ean_13", "qr_code"];
    vi.stubGlobal("BarcodeDetector", NativeDetector);
    const { loadDetector } = await importLoader();

    await loadDetector();

    expect(nativeConstructed).toHaveLength(0);
    expect(ponyfill.state.constructed).toEqual([{ formats: THREE_FORMATS }]);
  });

  it("loads the ponyfill when there is no native BarcodeDetector at all", async () => {
    vi.stubGlobal("BarcodeDetector", undefined);
    const { loadDetector } = await importLoader();

    await loadDetector();

    expect(ponyfill.state.constructed).toEqual([{ formats: THREE_FORMATS }]);
  });

  it("points the wasm locator to the bundled asset URL", async () => {
    vi.stubGlobal("BarcodeDetector", undefined);
    const { loadDetector } = await importLoader();

    await loadDetector();

    expect(ponyfill.state.setZXingModuleOverrides).toHaveBeenCalledTimes(1);
    const [overrides] = ponyfill.state.setZXingModuleOverrides.mock.calls[0] as [
      { locateFile: (path: string, prefix: string) => string },
    ];
    const url = overrides.locateFile("zxing_reader.wasm", "https://kilian.example/");
    expect(url).toMatch(/\.wasm$/);
  });

  it("rejects with a typed error when the ponyfill cannot be imported", async () => {
    vi.stubGlobal("BarcodeDetector", undefined);
    // The hoisted factory above ran in an earlier test and its result stays cached across resetModules(), so its
    // failImport switch is never read again; a fresh failing factory is registered for this test only.
    vi.doMock("barcode-detector/ponyfill", () => {
      throw new Error("Failed to fetch dynamically imported module");
    });
    try {
      const { loadDetector, DetectorLoadError } = await importLoader();

      const result = loadDetector();

      await expect(result).rejects.toBeInstanceOf(DetectorLoadError);
      await expect(result).rejects.toMatchObject({ code: "detector-load-failed" });
    } finally {
      vi.doMock("barcode-detector/ponyfill", () => ({
        BarcodeDetector: ponyfill.PonyBarcodeDetector,
        setZXingModuleOverrides: ponyfill.state.setZXingModuleOverrides,
      }));
    }
  });

  it("returns the same detector on a second call without loading again", async () => {
    vi.stubGlobal("BarcodeDetector", undefined);
    const { loadDetector } = await importLoader();

    const first = await loadDetector();
    const second = await loadDetector();

    expect(second).toBe(first);
    expect(ponyfill.state.constructed).toHaveLength(1);
  });
});
