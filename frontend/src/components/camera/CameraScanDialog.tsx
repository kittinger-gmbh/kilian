import { useCallback, useEffect, useId, useRef, useState } from "react";
import { t } from "../../i18n/de";
import { CloseIcon, SunIcon } from "../Icons";
import { playError, playSuccess } from "./feedbackTones";
import { loadDetector, type Detector } from "./loadDetector";
import { useCameraStream } from "./useCameraStream";
import styles from "./CameraScanDialog.module.css";

/**
 * `once`: the first code closes the camera (movement editors). `session`: like `once`, and the owner reopens the camera after
 * its follow-up dialog (inventory without Automatikmodus). `continuous`: stays open for code after code (Automatikmodus).
 */
export type CameraScanMode = "once" | "continuous" | "session";

/**
 * What the owner found for a code: `true` found or added (green frame), `false` unknown or refused (red frame). A promise keeps
 * the frame neutral until it settles; `void` counts as found.
 */
export type CameraCodeOutcome = void | boolean | Promise<boolean | void>;

export interface CameraScanDialogProps {
  mode: CameraScanMode;
  /** The digits of a recognised EAN-13, EAN-8 or UPC-A. */
  onCode: (digits: string) => CameraCodeOutcome;
  /** `code`: closed after a code (`once`, `session`); `user`: button, Escape or page hidden. Not called on unmount. */
  onClose: (reason?: "code" | "user") => void;
  /** The owner's last message (kept visible above the picture); the capture page uses the raised status bar instead. */
  statusMessage?: string;
  /** Beep for every code (high tone found, low pulses unknown); `false` when the owner plays its own tones (inventory). */
  feedback?: boolean;
}

/** At most this many detections per second. */
const DETECT_INTERVAL_MS = 100;
/** After a code was accepted, the same code is ignored for this long even if it left the view and came back. */
const REPEAT_BLOCK_MS = 1500;
/** A code seen again within this gap counts as still in view. */
const STILL_IN_VIEW_MS = 600;
const FLASH_MS = 1500;

/** Full-screen scanner dialog (research R17): the rear camera, a frame, "Licht" and "Kamera schließen". */
export function CameraScanDialog({
  mode,
  onCode,
  onClose,
  statusMessage,
  feedback = true,
}: CameraScanDialogProps) {
  const titleId = useId();
  const hintId = useId();
  const dialogRef = useRef<HTMLDivElement>(null);
  const videoRef = useRef<HTMLVideoElement>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  const [detector, setDetector] = useState<Detector | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [recognised, setRecognised] = useState<string | null>(null);
  const [outcome, setOutcome] = useState<"pending" | "ok" | "error">("ok");
  const outcomeToken = useRef(0);
  const finished = useRef(false);
  const modeRef = useRef(mode);
  const feedbackRef = useRef(feedback);

  const onCodeRef = useRef(onCode);
  const onCloseRef = useRef(onClose);
  useEffect(() => {
    onCodeRef.current = onCode;
    modeRef.current = mode;
    feedbackRef.current = feedback;
    onCloseRef.current = onClose;
  });

  // Frame loop: requestAnimationFrame, but a detection only every 100 ms and never two at once. It starts from the camera hook
  // as soon as the picture plays and the recogniser is loaded (no render in between).
  const startLoop = useCallback((video: HTMLVideoElement, stopCamera: () => void): (() => void) => {
    let frame = 0;
    let busy = false;
    let stopped = false;
    let last = Number.NEGATIVE_INFINITY;
    let lastCode = "";
    let acceptedAt = Number.NEGATIVE_INFINITY;
    let seenAt = Number.NEGATIVE_INFINITY;
    let active: Detector | null = null;

    const handle = (digits: string, now: number) => {
      const same = digits === lastCode;
      const inView = same && now - seenAt < STILL_IN_VIEW_MS;
      seenAt = now;
      if (same && (inView || now - acceptedAt < REPEAT_BLOCK_MS)) {
        return;
      }
      lastCode = digits;
      acceptedAt = now;
      setRecognised(digits);
      const token = ++outcomeToken.current;
      const settle = (result: boolean | void) => {
        if (feedbackRef.current) {
          (result === false ? playError : playSuccess)();
        }
        if (token === outcomeToken.current) {
          setOutcome(result === false ? "error" : "ok");
        }
      };
      const result = onCodeRef.current(digits);
      if (result instanceof Promise) {
        setOutcome("pending");
        result.then(settle, () => settle(false));
      } else {
        settle(result);
      }
      if (modeRef.current !== "continuous") {
        finished.current = true;
        stopCamera();
        onCloseRef.current("code");
      }
    };

    const tick = () => {
      frame = requestAnimationFrame(tick);
      const now = performance.now();
      if (!active || busy || stopped || finished.current || now - last < DETECT_INTERVAL_MS) {
        return;
      }
      last = now;
      busy = true;
      active
        .detect(video)
        .then((codes) => {
          const code = codes.find((candidate) => /^\d+$/.test(candidate.rawValue));
          if (code && !stopped && !finished.current) {
            handle(code.rawValue, performance.now());
          }
        })
        .catch(() => {
          // A frame that cannot be read (video not ready yet) is skipped.
        })
        .finally(() => {
          busy = false;
        });
    };

    let cancelled = false;
    loadDetector()
      .then((loaded) => {
        if (cancelled) return;
        active = loaded;
        setDetector(loaded);
        frame = requestAnimationFrame(tick);
      })
      .catch(() => !cancelled && setLoadFailed(true));
    return () => {
      cancelled = true;
      stopped = true;
      cancelAnimationFrame(frame);
    };
  }, []);

  const camera = useCameraStream(videoRef, startLoop);
  const { error, stop } = camera;

  const close = useCallback(
    (reason: "code" | "user") => {
      if (finished.current) {
        return;
      }
      finished.current = true;
      stop();
      onCloseRef.current(reason);
    },
    [stop],
  );
  const { hidden } = camera;
  useEffect(() => {
    if (hidden) {
      close("user");
    }
  }, [hidden, close]);

  useEffect(() => {
    closeRef.current?.focus();
  }, []);

  useEffect(() => {
    if (recognised === null || outcome === "pending") {
      return;
    }
    const timer = window.setTimeout(() => setRecognised(null), FLASH_MS);
    return () => window.clearTimeout(timer);
  }, [recognised, outcome]);

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        event.preventDefault();
        close("user");
      } else if (event.key === "Tab") {
        const buttons = Array.from(
          dialogRef.current?.querySelectorAll<HTMLButtonElement>("button:not([disabled])") ?? [],
        );
        const first = buttons[0];
        const lastButton = buttons[buttons.length - 1];
        if (!first || !lastButton) {
          return;
        }
        if (!dialogRef.current?.contains(document.activeElement)) {
          event.preventDefault();
          first.focus();
        } else if (event.shiftKey && document.activeElement === first) {
          event.preventDefault();
          lastButton.focus();
        } else if (!event.shiftKey && document.activeElement === lastButton) {
          event.preventDefault();
          first.focus();
        }
      }
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [close]);

  const problem = error ?? (loadFailed ? t("camera.error.failed") : null);
  const loading = problem === null && detector === null;

  return (
    <div
      ref={dialogRef}
      role="dialog"
      aria-modal="true"
      aria-labelledby={titleId}
      aria-describedby={hintId}
      className={styles.dialog}
      data-mode={mode}
    >
      <div className={styles.bar}>
        <h2 id={titleId} className={styles.title}>
          {t("camera.title")}
        </h2>
        <div className={styles.actions}>
          {camera.torchSupported && (
            <button
              type="button"
              tabIndex={0}
              className={styles.button}
              aria-pressed={camera.torchOn}
              onClick={camera.toggleTorch}
            >
              <SunIcon />
              <span>{t("camera.torch")}</span>
            </button>
          )}
          <button
            ref={closeRef}
            type="button"
            tabIndex={0}
            className={styles.button}
            onClick={() => close("user")}
          >
            <CloseIcon />
            <span>{t("camera.close")}</span>
          </button>
        </div>
      </div>
      {statusMessage !== undefined && statusMessage !== "" && (
        <p className={styles.status}>{statusMessage}</p>
      )}
      <div className={styles.stage}>
        <video ref={videoRef} className={styles.video} playsInline muted aria-hidden="true" />
        <div
          className={styles.frame}
          data-flash={recognised === null ? undefined : outcome === "pending" ? "pending" : outcome}
          aria-hidden="true"
        />
      </div>
      <div className={styles.footer}>
        <p id={hintId} className={styles.hint}>
          {t("camera.hint")}
        </p>
        <p aria-live="polite" className={styles.recognised}>
          {recognised !== null ? t("camera.recognised", { digits: recognised }) : ""}
        </p>
        {problem !== null && (
          <p role="alert" className={styles.error}>
            {problem}
          </p>
        )}
        {loading && <p className={styles.hint}>{t("camera.loading")}</p>}
      </div>
    </div>
  );
}
