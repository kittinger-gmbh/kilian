/**
 * Audible feedback of the capture page and the camera scanner (research R11). One `AudioContext` is created lazily and
 * resumed on the first key press or pointer press, because browsers start it suspended. Without
 * Web Audio (or when it cannot be created) the tones are silent; the status bar stays the feedback.
 */

const SUCCESS_FREQUENCY = 880;
const ERROR_FREQUENCY = 220;
const PULSE_SECONDS = 0.15;
const ERROR_GAP_SECONDS = 0.1;
const SUCCESS_SECONDS = 0.12;
const VOLUME = 0.2;

let context: AudioContext | null = null;

function getContext(): AudioContext | null {
  if (context) {
    return context;
  }
  const Constructor = globalThis.AudioContext;
  if (typeof Constructor !== "function") {
    return null;
  }
  try {
    context = new Constructor();
  } catch {
    return null;
  }
  const created = context;
  const resume = () => {
    document.removeEventListener("keydown", resume);
    document.removeEventListener("pointerdown", resume);
    created.resume().catch(() => {});
  };
  document.addEventListener("keydown", resume);
  document.addEventListener("pointerdown", resume);
  return created;
}

function tone(frequency: number, type: OscillatorType, startSeconds: number, seconds: number) {
  const audio = getContext();
  if (!audio) {
    return;
  }
  try {
    const start = audio.currentTime + startSeconds;
    const stop = start + seconds;
    const oscillator = audio.createOscillator();
    const gain = audio.createGain();
    oscillator.type = type;
    oscillator.frequency.value = frequency;
    gain.gain.setValueAtTime(VOLUME, start);
    gain.gain.linearRampToValueAtTime(0, stop);
    oscillator.connect(gain);
    gain.connect(audio.destination);
    oscillator.start(start);
    oscillator.stop(stop);
  } catch {
    // Sound is an extra cue; a failing audio device must not break the capture.
  }
}

/** One short high sine tone: a scan was saved. */
export function playSuccess() {
  tone(SUCCESS_FREQUENCY, "sine", 0, SUCCESS_SECONDS);
}

/** Two low square pulses: a scan failed. */
export function playError() {
  tone(ERROR_FREQUENCY, "square", 0, PULSE_SECONDS);
  tone(ERROR_FREQUENCY, "square", PULSE_SECONDS + ERROR_GAP_SECONDS, PULSE_SECONDS);
}

/**
 * Creates the audio context and resumes it. Call it from a click or key press (the button that opens the camera), because a
 * scan that arrives later is no user gesture and a suspended context would stay silent.
 */
export function prepareAudio() {
  getContext()
    ?.resume()
    .catch(() => {});
}
