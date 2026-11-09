import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

interface FakeOscillator {
  type: string;
  frequency: { value: number };
  connect: ReturnType<typeof vi.fn>;
  start: ReturnType<typeof vi.fn>;
  stop: ReturnType<typeof vi.fn>;
}

/** Records every oscillator the tones create; `resume` is a mock so the tests can count calls. */
class FakeAudioContext {
  static instances: FakeAudioContext[] = [];
  static oscillators: FakeOscillator[] = [];
  state = "suspended";
  currentTime = 0;
  destination = {};
  resume = vi.fn(() => Promise.resolve());

  constructor() {
    FakeAudioContext.instances.push(this);
  }

  createOscillator(): FakeOscillator {
    const oscillator: FakeOscillator = {
      type: "sine",
      frequency: { value: 0 },
      connect: vi.fn(),
      start: vi.fn(),
      stop: vi.fn(),
    };
    FakeAudioContext.oscillators.push(oscillator);
    return oscillator;
  }

  createGain() {
    return {
      gain: {
        value: 1,
        setValueAtTime: vi.fn(),
        linearRampToValueAtTime: vi.fn(),
        exponentialRampToValueAtTime: vi.fn(),
      },
      connect: vi.fn(),
    };
  }
}

/** Seconds between the scheduled start and stop of an oscillator. */
function pulseLength(oscillator: FakeOscillator | undefined): number {
  const start = oscillator?.start.mock.calls[0]?.[0] as number;
  const stop = oscillator?.stop.mock.calls[0]?.[0] as number;
  return stop - start;
}

type ToneModule = typeof import("../../../src/sections/inventory/feedbackTones");

async function loadTones(): Promise<ToneModule> {
  // A fresh module per test: the AudioContext is created once per module instance.
  vi.resetModules();
  return import("../../../src/sections/inventory/feedbackTones");
}

describe("feedbackTones", () => {
  beforeEach(() => {
    FakeAudioContext.instances = [];
    FakeAudioContext.oscillators = [];
    vi.stubGlobal("AudioContext", FakeAudioContext);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("plays one 880 Hz sine tone of 120 ms for a success", async () => {
    const { playSuccess } = await loadTones();
    playSuccess();
    expect(FakeAudioContext.oscillators).toHaveLength(1);
    const [oscillator] = FakeAudioContext.oscillators;
    expect(oscillator?.type).toBe("sine");
    expect(oscillator?.frequency.value).toBe(880);
    expect(pulseLength(oscillator)).toBeCloseTo(0.12, 5);
  });

  it("plays two 220 Hz square pulses of 150 ms for an error", async () => {
    const { playError } = await loadTones();
    playError();
    expect(FakeAudioContext.oscillators).toHaveLength(2);
    for (const oscillator of FakeAudioContext.oscillators) {
      expect(oscillator.type).toBe("square");
      expect(oscillator.frequency.value).toBe(220);
      expect(pulseLength(oscillator)).toBeCloseTo(0.15, 5);
    }
  });

  it("creates one AudioContext for all tones", async () => {
    const { playSuccess, playError } = await loadTones();
    playSuccess();
    playError();
    playSuccess();
    expect(FakeAudioContext.instances).toHaveLength(1);
  });

  it("resumes the suspended context on the first keydown or pointerdown of the document", async () => {
    const { playSuccess } = await loadTones();
    playSuccess();
    const [context] = FakeAudioContext.instances;
    expect(context?.resume).not.toHaveBeenCalled();

    document.dispatchEvent(new KeyboardEvent("keydown", { key: "1" }));
    expect(context?.resume).toHaveBeenCalledTimes(1);

    document.dispatchEvent(new Event("pointerdown"));
    expect(context?.resume).toHaveBeenCalledTimes(1);
  });

  it("resumes on a pointerdown when that comes first", async () => {
    const { playError } = await loadTones();
    playError();
    const [context] = FakeAudioContext.instances;
    document.dispatchEvent(new Event("pointerdown"));
    expect(context?.resume).toHaveBeenCalledTimes(1);
  });

  it("stays silent without the Web Audio API", async () => {
    vi.stubGlobal("AudioContext", undefined);
    const { playSuccess, playError } = await loadTones();
    expect(() => {
      playSuccess();
      playError();
    }).not.toThrow();
    expect(FakeAudioContext.oscillators).toHaveLength(0);
  });

  it("stays silent when the AudioContext cannot be created", async () => {
    vi.stubGlobal(
      "AudioContext",
      class {
        constructor() {
          throw new Error("blocked");
        }
      },
    );
    const { playError } = await loadTones();
    expect(() => playError()).not.toThrow();
  });
});
