// Red until T080 (feature 007, US7; specs/007-inventur/spec.md "Camera scanner", research R17). Contract for the
// implementation, as these tests define it:
//   - Component: frontend/src/components/camera/CameraScanDialog.tsx (default export is not used; named export).
//   - Props: { mode: "once" | "continuous" | "session"; onCode(digits: string): void;
//              onClose(reason?: "code" | "user"): void; statusMessage?: string }
//       "once" and "session" call onCode(digits) and then onClose("code"); every other close (button, Escape,
//       unmount, hidden page) calls onClose("user") or nothing on unmount. "continuous" never closes by itself.
//   - Dialog role "dialog" named "Kamera-Scanner"; video playsInline muted; hint "Barcode in den Rahmen halten.";
//     button "Licht" (torch toggle, only when track.getCapabilities().torch exists); button "Kamera schließen" and
//     Escape close it.
//   - Camera: navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } }); frames are passed to the
//     detector from loadDetector() at most every 100 ms (requestAnimationFrame throttled, faked here with timers).
//   - Recognised code: flash "Erkannt: {digits}" in an aria-live="polite" region.
//   - Continuous rule (R17): a code is accepted once while it stays in view; the same code is ignored for 1,5 s
//     after its acceptance even when it left and came back; a different code is accepted at once.
//   - Start errors: DOMException "NotAllowedError" → "Kein Kamerazugriff. Bitte den Zugriff in den
//     Browsereinstellungen erlauben."; anything else → "Die Kamera konnte nicht gestartet werden." (role alert).
//   - Tracks are stopped on close, on unmount and on visibilitychange to hidden.
//   - The detector module is mocked here: loadDetector() resolves a detector that reports `scene.visible`.

import { act, fireEvent, render, screen } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CameraScanDialog } from "../../../src/components/camera/CameraScanDialog";
import { playError, playSuccess } from "../../../src/components/camera/feedbackTones";

const EAN = "4006381333931";
const OTHER_EAN = "4000000000006";

const scene = vi.hoisted(() => ({ visible: null as string | null }));

vi.mock("../../../src/components/camera/loadDetector", () => ({
  loadDetector: async () => ({
    detect: async () => (scene.visible ? [{ rawValue: scene.visible, format: "ean_13" }] : []),
  }),
  DetectorLoadError: class DetectorLoadError extends Error {
    code = "detector-load-failed";
  },
}));

vi.mock("../../../src/components/camera/feedbackTones", () => ({
  playSuccess: vi.fn(),
  playError: vi.fn(),
  prepareAudio: vi.fn(),
}));

interface FakeTrack {
  kind: "video";
  stop: ReturnType<typeof vi.fn>;
  getCapabilities: () => { torch?: boolean };
  applyConstraints: ReturnType<typeof vi.fn>;
}

let tracks: FakeTrack[];
let getUserMedia: ReturnType<typeof vi.fn>;

function fakeTrack(torch: boolean): FakeTrack {
  return {
    kind: "video",
    stop: vi.fn(),
    getCapabilities: () => (torch ? { torch: true } : {}),
    applyConstraints: vi.fn(async () => {}),
  };
}

function fakeStream(track: FakeTrack) {
  return { getTracks: () => [track], getVideoTracks: () => [track] };
}

/** Lets the frame loop run for `ms` of fake time (detections come every 100 ms). */
async function run(ms: number) {
  await vi.advanceTimersByTimeAsync(ms);
}

const dialog = () => screen.getByRole("dialog", { name: "Kamera-Scanner" });
const frame = () => dialog().querySelector<HTMLElement>("[data-flash], [class*=frame]")!;

beforeEach(() => {
  vi.useFakeTimers({
    toFake: [
      "setTimeout",
      "clearTimeout",
      "requestAnimationFrame",
      "cancelAnimationFrame",
      "Date",
      "performance",
    ],
  });
  scene.visible = null;
  vi.mocked(playSuccess).mockClear();
  vi.mocked(playError).mockClear();
  tracks = [];
  getUserMedia = vi.fn(async () => {
    const track = fakeTrack(true);
    tracks.push(track);
    return fakeStream(track);
  });
  Object.defineProperty(navigator, "mediaDevices", {
    configurable: true,
    value: { getUserMedia, enumerateDevices: vi.fn(async () => [{ kind: "videoinput" }]) },
  });
  HTMLMediaElement.prototype.play = vi.fn(async () => {});
});

afterEach(() => {
  vi.useRealTimers();
});

describe("CameraScanDialog", () => {
  it("opens the rear camera in a dialog with the frame hint", async () => {
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);

    expect(getUserMedia).toHaveBeenCalledWith(
      expect.objectContaining({ video: expect.objectContaining({ facingMode: "environment" }) }),
    );
    expect(dialog()).toBeTruthy();
    expect(screen.getByText("Barcode in den Rahmen halten.")).toBeTruthy();
  });

  it("offers the light switch only where the camera supports torch", async () => {
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);

    expect(screen.getByRole("button", { name: "Licht" })).toBeTruthy();
  });

  it("hides the light switch without torch support", async () => {
    getUserMedia.mockImplementationOnce(async () => {
      const track = fakeTrack(false);
      tracks.push(track);
      return fakeStream(track);
    });
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);

    expect(screen.queryByRole("button", { name: "Licht" })).toBeNull();
  });

  it("switches the torch on through the track constraints", async () => {
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);

    // fireEvent: user-event's async wrapper waits on a real setTimeout, which the faked clock never fires.
    fireEvent.click(screen.getByRole("button", { name: "Licht" }));
    await run(0);

    expect(tracks[0]!.applyConstraints).toHaveBeenCalledWith({
      advanced: [{ torch: true }],
    });
  });

  it("closes with the button 'Kamera schließen' and stops the tracks", async () => {
    const onClose = vi.fn();
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={onClose} />);
    await run(0);

    fireEvent.click(screen.getByRole("button", { name: "Kamera schließen" }));

    expect(onClose).toHaveBeenCalled();
    expect(tracks[0]!.stop).toHaveBeenCalled();
  });

  it("closes with Escape", async () => {
    const onClose = vi.fn();
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={onClose} />);
    await run(0);

    fireEvent.keyDown(dialog(), { key: "Escape" });

    expect(onClose).toHaveBeenCalled();
    expect(tracks[0]!.stop).toHaveBeenCalled();
  });

  it("once: passes the digits to onCode, then closes and stops the camera", async () => {
    const onCode = vi.fn();
    const onClose = vi.fn();
    scene.visible = EAN;
    render(<CameraScanDialog mode="once" onCode={onCode} onClose={onClose} />);
    await run(300);

    expect(onCode).toHaveBeenCalledTimes(1);
    expect(onCode).toHaveBeenCalledWith(EAN);
    expect(onClose).toHaveBeenCalledWith("code");
    expect(tracks[0]!.stop).toHaveBeenCalled();
  });

  it("plays the success tone for a found code", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="once" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(300);

    expect(playSuccess).toHaveBeenCalledTimes(1);
    expect(playError).not.toHaveBeenCalled();
  });

  it("plays the error tone once the owner reports an unknown code", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="once" onCode={async () => false} onClose={vi.fn()} />);
    await run(300);

    expect(playError).toHaveBeenCalledTimes(1);
    expect(playSuccess).not.toHaveBeenCalled();
  });

  it("stays silent when the owner plays its own tones", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="once" feedback={false} onCode={vi.fn()} onClose={vi.fn()} />);
    await run(300);

    expect(playSuccess).not.toHaveBeenCalled();
    expect(playError).not.toHaveBeenCalled();
  });

  it("continuous: stays open and does not repeat a code held in view", async () => {
    const onCode = vi.fn();
    const onClose = vi.fn();
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={onCode} onClose={onClose} />);
    await run(1000);

    expect(onCode).toHaveBeenCalledTimes(1);
    expect(onCode).toHaveBeenCalledWith(EAN);
    expect(onClose).not.toHaveBeenCalled();
    expect(dialog()).toBeTruthy();
  });

  it("continuous: a code that left the view and came back within 1,5 s is ignored", async () => {
    const onCode = vi.fn();
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={onCode} onClose={vi.fn()} />);
    await run(200);
    scene.visible = null;
    await run(200);
    scene.visible = EAN;
    await run(400);

    expect(onCode).toHaveBeenCalledTimes(1);
  });

  it("continuous: the same code is accepted again after 1,5 s, when it is back in view", async () => {
    const onCode = vi.fn();
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={onCode} onClose={vi.fn()} />);
    await run(200);
    scene.visible = null;
    await run(1700);
    scene.visible = EAN;
    await run(200);

    expect(onCode).toHaveBeenCalledTimes(2);
  });

  it("continuous: a different code is accepted at once", async () => {
    const onCode = vi.fn();
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={onCode} onClose={vi.fn()} />);
    await run(200);
    scene.visible = OTHER_EAN;
    await run(200);

    expect(onCode.mock.calls.map((call) => call[0])).toEqual([EAN, OTHER_EAN]);
  });

  it("shows the recognised digits in a polite live region", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(200);

    const message = screen.getByText(`Erkannt: ${EAN}`);
    expect(message.closest("[aria-live]")?.getAttribute("aria-live")).toBe("polite");
  });

  it("flashes the frame green when the owner found the code", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={() => true} onClose={vi.fn()} />);
    await run(200);

    expect(frame().getAttribute("data-flash")).toBe("ok");
  });

  it("treats a void result as found (green)", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(200);

    expect(frame().getAttribute("data-flash")).toBe("ok");
  });

  it("flashes the frame red when the owner did not find the code", async () => {
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={() => false} onClose={vi.fn()} />);
    await run(200);

    expect(frame().getAttribute("data-flash")).toBe("error");
    await run(1600);
    expect(frame().hasAttribute("data-flash")).toBe(false);
  });

  it("stays neutral while the outcome is pending, then shows it", async () => {
    let settle: (found: boolean) => void = () => {};
    const onCode = vi.fn(() => new Promise<boolean>((resolve) => (settle = resolve)));
    scene.visible = EAN;
    render(<CameraScanDialog mode="continuous" onCode={onCode} onClose={vi.fn()} />);
    await run(2000);

    expect(frame().getAttribute("data-flash")).toBe("pending");
    await act(async () => settle(false));
    expect(frame().getAttribute("data-flash")).toBe("error");
  });

  it("shows the owner's status message above the camera image", async () => {
    render(
      <CameraScanDialog
        mode="continuous"
        onCode={vi.fn()}
        onClose={vi.fn()}
        statusMessage="„Kaffeebohnen“ +1"
      />,
    );
    await run(0);

    expect(dialog().textContent).toContain("„Kaffeebohnen“ +1");
  });

  it("stops the tracks on unmount", async () => {
    const { unmount } = render(
      <CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />,
    );
    await run(0);

    unmount();

    expect(tracks[0]!.stop).toHaveBeenCalled();
  });

  it("stops the tracks when the page becomes hidden", async () => {
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);
    Object.defineProperty(document, "visibilityState", { configurable: true, value: "hidden" });

    document.dispatchEvent(new Event("visibilitychange"));

    expect(tracks[0]!.stop).toHaveBeenCalled();
    Object.defineProperty(document, "visibilityState", { configurable: true, value: "visible" });
  });

  it("explains a refused camera permission in German", async () => {
    getUserMedia.mockImplementationOnce(async () => {
      throw new DOMException("Permission denied", "NotAllowedError");
    });
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);

    expect(screen.getByRole("alert").textContent).toBe(
      "Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben.",
    );
  });

  it("explains any other start error in German", async () => {
    getUserMedia.mockImplementationOnce(async () => {
      throw new DOMException("Device busy", "NotReadableError");
    });
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);

    expect(screen.getByRole("alert").textContent).toBe("Die Kamera konnte nicht gestartet werden.");
  });

  it("has no accessibility violations", async () => {
    render(<CameraScanDialog mode="continuous" onCode={vi.fn()} onClose={vi.fn()} />);
    await run(0);
    // axe schedules with setTimeout, which the faked clock would never fire.
    vi.useRealTimers();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
