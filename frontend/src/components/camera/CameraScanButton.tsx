import { useCallback, useEffect, useImperativeHandle, useState, type RefObject } from "react";
import { t } from "../../i18n/de";
import { CameraIcon } from "../Icons";
import { prepareAudio } from "./feedbackTones";
import { CameraScanDialog, type CameraCodeOutcome, type CameraScanMode } from "./CameraScanDialog";
import styles from "./CameraScanButton.module.css";

/** What the owner of a `session` button can do: open the camera again after its follow-up dialog saved. */
export interface CameraSessionHandle {
  resume(): void;
}

export interface CameraScanButtonProps {
  mode: CameraScanMode;
  /** The digits of a recognised code; the owner runs the same handler as for typed input. */
  onCode: (digits: string) => CameraCodeOutcome;
  /** The camera closed: `code` after a code (`once`, `session`), `user` by button, Escape or hidden page. */
  onClose?: (reason?: "code" | "user") => void;
  /** Receives `resume()`; the owner calls it in `session` mode. */
  sessionRef?: RefObject<CameraSessionHandle | null>;
  /** Beep per code; `false` when the owner plays its own tones. Default `true`. */
  feedback?: boolean;
}

/** The browser can open a camera: secure page and `getUserMedia`; a video input is checked separately. */
function cameraPossible(): boolean {
  return (
    window.isSecureContext === true && typeof navigator.mediaDevices?.getUserMedia === "function"
  );
}

/**
 * Icon button "Mit Kamera scannen" (research R17). Renders nothing unless the page is secure, `getUserMedia` exists and
 * `enumerateDevices` lists a video input; the check runs once on mount.
 */
export function CameraScanButton({
  mode,
  onCode,
  onClose,
  sessionRef,
  feedback = true,
}: CameraScanButtonProps) {
  const [available, setAvailable] = useState(false);
  const [open, setOpen] = useState(false);

  useEffect(() => {
    let cancelled = false;
    if (!cameraPossible() || typeof navigator.mediaDevices.enumerateDevices !== "function") {
      return;
    }
    navigator.mediaDevices
      .enumerateDevices()
      .then((devices) => {
        if (!cancelled) setAvailable(devices.some((device) => device.kind === "videoinput"));
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, []);

  useImperativeHandle(sessionRef, () => ({ resume: () => setOpen(true) }), []);

  const handleClose = useCallback(
    (reason?: "code" | "user") => {
      setOpen(false);
      onClose?.(reason);
    },
    [onClose],
  );

  if (!available) {
    return null;
  }
  return (
    <>
      <button
        type="button"
        tabIndex={0}
        className={styles.button}
        aria-label={t("camera.button")}
        title={t("camera.button")}
        onClick={() => {
          prepareAudio();
          setOpen(true);
        }}
      >
        <CameraIcon />
      </button>
      {open && (
        <CameraScanDialog mode={mode} onCode={onCode} onClose={handleClose} feedback={feedback} />
      )}
    </>
  );
}
