// Red until T081 (feature 006, US7, research R17). Contract for the implementation, as these tests define it:
//   - Component: frontend/src/components/camera/CameraScanButton.tsx, named export CameraScanButton.
//   - Props: { mode: "once" | "continuous" | "session"; onCode(digits: string): void; onClose?(): void;
//              sessionRef?: { current: CameraSessionHandle | null } }
//       where CameraSessionHandle = { resume(): void }. The button publishes its handle in sessionRef; resume() opens
//       the camera dialog again (the owner calls it after a saved count in session mode).
//   - Icon button named "Mit Kamera scannen". It renders nothing (not even a disabled button) unless
//     window.isSecureContext is true, navigator.mediaDevices.getUserMedia exists and enumerateDevices() lists a
//     "videoinput". The check runs once on mount; the button appears only after it passed.
//   - Click opens CameraScanDialog (role "dialog", name "Kamera-Scanner"); the dialog's mode is the button's mode.
//   - once / session: a code closes the dialog and calls onCode; continuous keeps it open.
//   - The camera module is mocked for the detector only (loadDetector), so the real dialog runs.

import { act } from "react";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CameraScanButton } from "../../../src/components/camera/CameraScanButton";

const EAN = "4006381333931";

const scene = vi.hoisted(() => ({ visible: null as string | null }));

vi.mock("../../../src/components/camera/loadDetector", () => ({
  loadDetector: async () => ({
    detect: async () => (scene.visible ? [{ rawValue: scene.visible, format: "ean_13" }] : []),
  }),
  DetectorLoadError: class DetectorLoadError extends Error {
    code = "detector-load-failed";
  },
}));

const button = () => screen.queryByRole("button", { name: "Mit Kamera scannen" });

function fakeTrack() {
  return {
    kind: "video",
    stop: vi.fn(),
    getCapabilities: () => ({}),
    applyConstraints: vi.fn(async () => {}),
  };
}

/** Makes the browser look like a phone with a camera: secure page, getUserMedia and a video input. */
function withCamera(devices: { kind: string }[] = [{ kind: "videoinput" }]) {
  Object.defineProperty(window, "isSecureContext", { configurable: true, value: true });
  Object.defineProperty(navigator, "mediaDevices", {
    configurable: true,
    value: {
      getUserMedia: vi.fn(async () => {
        const track = fakeTrack();
        return { getTracks: () => [track], getVideoTracks: () => [track] };
      }),
      enumerateDevices: vi.fn(async () => devices),
    },
  });
  HTMLMediaElement.prototype.play = vi.fn(async () => {});
}

beforeEach(() => {
  scene.visible = null;
  withCamera();
});

afterEach(() => {
  Object.defineProperty(window, "isSecureContext", { configurable: true, value: true });
  Reflect.deleteProperty(navigator, "mediaDevices");
});

describe("CameraScanButton", () => {
  it("is hidden on a page that is not a secure context", async () => {
    Object.defineProperty(window, "isSecureContext", { configurable: true, value: false });
    render(<CameraScanButton mode="once" onCode={vi.fn()} />);

    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(button()).toBeNull();
  });

  it("is hidden without getUserMedia", async () => {
    Object.defineProperty(navigator, "mediaDevices", { configurable: true, value: {} });
    render(<CameraScanButton mode="once" onCode={vi.fn()} />);

    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(button()).toBeNull();
  });

  it("is hidden without a video input", async () => {
    withCamera([{ kind: "audioinput" }]);
    render(<CameraScanButton mode="once" onCode={vi.fn()} />);

    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(button()).toBeNull();
  });

  it("is shown when the camera is available", async () => {
    render(<CameraScanButton mode="once" onCode={vi.fn()} />);

    expect(await screen.findByRole("button", { name: "Mit Kamera scannen" })).toBeTruthy();
  });

  it("opens the camera dialog on click", async () => {
    const user = userEvent.setup();
    render(<CameraScanButton mode="continuous" onCode={vi.fn()} />);

    await user.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

    expect(screen.getByRole("dialog", { name: "Kamera-Scanner" })).toBeTruthy();
  });

  it("once: a recognised code reaches onCode and closes the dialog", async () => {
    const user = userEvent.setup();
    const onCode = vi.fn();
    render(<CameraScanButton mode="once" onCode={onCode} />);
    await user.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

    scene.visible = EAN;

    await waitFor(() => expect(onCode).toHaveBeenCalledWith(EAN));
    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: "Kamera-Scanner" })).toBeNull(),
    );
  });

  it("session: a code closes the dialog, resume() opens it again", async () => {
    const user = userEvent.setup();
    const onCode = vi.fn();
    const sessionRef = { current: null as { resume(): void } | null };
    render(<CameraScanButton mode="session" onCode={onCode} sessionRef={sessionRef} />);
    await user.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

    scene.visible = EAN;
    await waitFor(() => expect(onCode).toHaveBeenCalledWith(EAN));
    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: "Kamera-Scanner" })).toBeNull(),
    );

    scene.visible = null;
    act(() => sessionRef.current?.resume());

    expect(await screen.findByRole("dialog", { name: "Kamera-Scanner" })).toBeTruthy();
  });

  it("session: a closed camera without a code stays closed until resume()", async () => {
    const user = userEvent.setup();
    const onCode = vi.fn();
    const sessionRef = { current: null as { resume(): void } | null };
    render(<CameraScanButton mode="session" onCode={onCode} sessionRef={sessionRef} />);
    await user.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

    await user.click(screen.getByRole("button", { name: "Kamera schließen" }));

    expect(screen.queryByRole("dialog", { name: "Kamera-Scanner" })).toBeNull();
    expect(onCode).not.toHaveBeenCalled();
    expect(typeof sessionRef.current?.resume).toBe("function");
  });

  it("continuous: the dialog stays open after a code", async () => {
    const user = userEvent.setup();
    const onCode = vi.fn();
    render(<CameraScanButton mode="continuous" onCode={onCode} />);
    await user.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

    scene.visible = EAN;

    await waitFor(() => expect(onCode).toHaveBeenCalledWith(EAN));
    expect(screen.getByRole("dialog", { name: "Kamera-Scanner" })).toBeTruthy();
  });

  it("has no accessibility violations with the camera dialog open", async () => {
    const user = userEvent.setup();
    render(<CameraScanButton mode="session" onCode={vi.fn()} />);
    await user.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));
    expect(screen.getByRole("dialog", { name: "Kamera-Scanner" })).toBeTruthy();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
