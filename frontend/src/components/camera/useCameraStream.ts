import { useCallback, useEffect, useRef, useState, type RefObject } from "react";
import { t } from "../../i18n/de";

export interface CameraStream {
  /** A German start error (permission refused, no device, in use); `null` while the camera runs or starts. */
  /** The page became hidden: the camera is already off and the owner should close the dialog. */
  hidden: boolean;
  error: string | null;
  /** The camera has delivered a stream and the video plays. */
  ready: boolean;
  torchSupported: boolean;
  torchOn: boolean;
  toggleTorch: () => void;
  /** Switches the camera off (all tracks stopped); safe to call more than once. */
  stop: () => void;
}

interface TorchCapabilities extends MediaTrackCapabilities {
  torch?: boolean;
}

/**
 * The rear camera as a `MediaStream` shown in `videoRef` (research R17). The tracks are stopped on `stop()`, on unmount and
 * when the page becomes hidden (`hidden` then tells the owner, so the dialog closes instead of showing a dead picture).
 */
export function useCameraStream(
  videoRef: RefObject<HTMLVideoElement | null>,
  /**
   * Called as soon as the picture plays (not through a render, so nothing waits for React) with the video and `stop`; the
   * returned function runs when the camera is stopped. The dialog starts its detection loop here.
   */
  onPlaying?: (video: HTMLVideoElement, stop: () => void) => (() => void) | void,
): CameraStream {
  const [error, setError] = useState<string | null>(null);
  const [ready, setReady] = useState(false);
  const [torchSupported, setTorchSupported] = useState(false);
  const [torchOn, setTorchOn] = useState(false);
  const streamRef = useRef<MediaStream | null>(null);
  const [hidden, setHidden] = useState(false);
  const onPlayingRef = useRef(onPlaying);
  const playingCleanup = useRef<(() => void) | null>(null);
  useEffect(() => {
    onPlayingRef.current = onPlaying;
  });

  const stop = useCallback(() => {
    playingCleanup.current?.();
    playingCleanup.current = null;
    streamRef.current?.getTracks().forEach((track) => track.stop());
    streamRef.current = null;
    const video = videoRef.current;
    if (video) {
      video.srcObject = null;
    }
  }, [videoRef]);

  useEffect(() => {
    let cancelled = false;
    const start = async () => {
      try {
        const stream = await navigator.mediaDevices.getUserMedia({
          video: { facingMode: "environment" },
          audio: false,
        });
        if (cancelled) {
          stream.getTracks().forEach((track) => track.stop());
          return;
        }
        streamRef.current = stream;
        const track = stream.getVideoTracks()[0];
        const capabilities = track?.getCapabilities?.() as TorchCapabilities | undefined;
        setTorchSupported(capabilities?.torch === true);
        const video = videoRef.current;
        if (video) {
          video.srcObject = stream;
          await video.play().catch(() => {});
          if (!cancelled) {
            playingCleanup.current = onPlayingRef.current?.(video, stop) ?? null;
          }
        }
        if (!cancelled) {
          setReady(true);
        }
      } catch (failure) {
        if (!cancelled) {
          const denied = failure instanceof DOMException && failure.name === "NotAllowedError";
          setError(t(denied ? "camera.error.denied" : "camera.error.failed"));
        }
      }
    };
    void start();
    return () => {
      cancelled = true;
      stop();
    };
  }, [videoRef, stop]);

  useEffect(() => {
    const onVisibility = () => {
      if (document.visibilityState === "hidden") {
        stop();
        setHidden(true);
      }
    };
    document.addEventListener("visibilitychange", onVisibility);
    return () => document.removeEventListener("visibilitychange", onVisibility);
  }, [stop]);

  const toggleTorch = useCallback(() => {
    const track = streamRef.current?.getVideoTracks()[0];
    if (!track) {
      return;
    }
    const next = !torchOn;
    track
      .applyConstraints({ advanced: [{ torch: next } as MediaTrackConstraintSet] })
      .then(() => setTorchOn(next))
      .catch(() => setTorchSupported(false));
  }, [torchOn]);

  return { hidden, error, ready, torchSupported, torchOn, toggleTorch, stop };
}
