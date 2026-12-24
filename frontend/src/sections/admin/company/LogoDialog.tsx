import { useEffect, useId, useRef, useState, type ChangeEvent } from "react";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import { ViewState } from "../../../components/ViewState";
import {
  LOGO_ACCEPTED_TYPES,
  LOGO_MAX_BYTES,
  fileToSource,
  logoToPbm,
  type PbmImage,
} from "./logoToPbm";
import logoStyles from "./LogoDialog.module.css";

/** The converted logo as the page keeps it: binary PBM and its size in dots. */
export interface LogoResult {
  pbm: Uint8Array;
  width: number;
  height: number;
}

interface LogoDialogProps {
  open: boolean;
  onClose: () => void;
  onApply: (logo: LogoResult) => void;
}

const DEFAULT_THRESHOLD = 128;

/** Converts the chosen file with the current options: PBM at the printer's size, 1 bit per dot. */
async function convert(file: File, threshold: number, dither: boolean): Promise<PbmImage> {
  const source = await fileToSource(file);
  return logoToPbm(source, { threshold, dither });
}

/** Draws the 1-bit result at 1:1 (black dots where the PBM has a 1). */
function drawPbm(canvas: HTMLCanvasElement, image: PbmImage) {
  canvas.width = image.width;
  canvas.height = image.height;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;
  const bytesPerRow = Math.ceil(image.width / 8);
  // The bits are the last bytes of the P4 file; the header before them has no fixed length here.
  const offset = image.pbm.length - bytesPerRow * image.height;
  const pixels = ctx.createImageData(image.width, image.height);
  for (let y = 0; y < image.height; y += 1) {
    for (let x = 0; x < image.width; x += 1) {
      const byte = image.pbm[offset + y * bytesPerRow + (x >> 3)] ?? 0;
      const black = ((byte >> (7 - (x & 7))) & 1) === 1;
      const i = (y * image.width + x) * 4;
      pixels.data[i] = black ? 0 : 255;
      pixels.data[i + 1] = black ? 0 : 255;
      pixels.data[i + 2] = black ? 0 : 255;
      pixels.data[i + 3] = 255;
    }
  }
  ctx.putImageData(pixels, 0, 0);
}

/**
 * "Logo hochladen": the file (PNG, JPEG or SVG up to 2 MB), the brightness threshold, the dithering switch and the
 * 1-bit result at 1:1. "Übernehmen" hands the PBM to the page, which sends it with the next save.
 */
export function LogoDialog({ open, onClose, onApply }: LogoDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.hasAttribute("open")) {
      dialog.showModal();
      dialog.querySelector<HTMLElement>("input")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
    }
  }, [open]);

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) onClose();
      }}
    >
      {open && <LogoForm titleId={titleId} onClose={onClose} onApply={onApply} />}
    </dialog>
  );
}

function LogoForm({
  titleId,
  onClose,
  onApply,
}: {
  titleId: string;
  onClose: () => void;
  onApply: (logo: LogoResult) => void;
}) {
  const baseId = useId();
  const [file, setFile] = useState<File | null>(null);
  const [threshold, setThreshold] = useState(DEFAULT_THRESHOLD);
  const [dither, setDither] = useState(false);
  const [result, setResult] = useState<PbmImage | null>(null);
  const [error, setError] = useState<MessageKey | null>(null);
  const [applying, setApplying] = useState(false);
  const canvasRef = useRef<HTMLCanvasElement>(null);

  // The preview follows the file and the options.
  useEffect(() => {
    if (!file) return;
    let cancelled = false;
    convert(file, threshold, dither).then(
      (image) => {
        if (!cancelled) setResult(image);
      },
      () => {
        if (!cancelled) {
          setResult(null);
          setError("company.logo.error.read");
        }
      },
    );
    return () => {
      cancelled = true;
    };
  }, [file, threshold, dither]);

  useEffect(() => {
    if (result && canvasRef.current) drawPbm(canvasRef.current, result);
  }, [result]);

  const choose = (event: ChangeEvent<HTMLInputElement>) => {
    const chosen = event.target.files?.[0];
    if (!chosen) return;
    if (!LOGO_ACCEPTED_TYPES.includes(chosen.type)) {
      setFile(null);
      setResult(null);
      setError("company.logo.error.type");
      return;
    }
    if (chosen.size > LOGO_MAX_BYTES) {
      setFile(null);
      setResult(null);
      setError("company.logo.error.tooLarge");
      return;
    }
    setError(null);
    setFile(chosen);
  };

  const apply = async () => {
    if (!file || applying) return;
    setApplying(true);
    try {
      const image = await convert(file, threshold, dither);
      onApply({ pbm: image.pbm, width: image.width, height: image.height });
    } catch {
      setError("company.logo.error.read");
      setApplying(false);
    }
  };

  const fileId = `${baseId}-file`;
  const thresholdId = `${baseId}-threshold`;
  const errorId = `${baseId}-error`;

  return (
    <form
      noValidate
      className={logoStyles.form}
      onSubmit={(event) => {
        event.preventDefault();
        void apply();
      }}
    >
      <h2 id={titleId} className={styles.title}>
        {t("company.logo.dialog.title")}
      </h2>
      <div className={styles.field}>
        <label htmlFor={fileId} className={logoStyles.label}>
          {t("company.logo.file")}
        </label>
        <input
          id={fileId}
          type="file"
          accept={LOGO_ACCEPTED_TYPES.join(",")}
          aria-invalid={error !== null}
          aria-describedby={error ? errorId : undefined}
          onChange={choose}
        />
        {error && (
          <p id={errorId} role="alert" className={styles.error}>
            {t(error)}
          </p>
        )}
      </div>
      <div className={logoStyles.row}>
        <label htmlFor={thresholdId} className={logoStyles.label}>
          {t("company.logo.threshold")}
        </label>
        <input
          id={thresholdId}
          type="range"
          min={0}
          max={255}
          value={threshold}
          onChange={(event) => setThreshold(Number(event.target.value))}
        />
      </div>
      <label className={logoStyles.toggle}>
        <input
          type="checkbox"
          role="switch"
          aria-checked={dither}
          checked={dither}
          onChange={(event) => setDither(event.target.checked)}
        />
        <span>{t("company.logo.dithering")}</span>
      </label>
      {result ? (
        <div className={logoStyles.result}>
          <canvas
            ref={canvasRef}
            role="img"
            aria-label={t("company.logo.result", { width: result.width, height: result.height })}
            className={logoStyles.canvas}
          />
          <p className={styles.hint}>
            {t("company.logo.result", { width: result.width, height: result.height })}
          </p>
        </div>
      ) : (
        !file && <ViewState kind="empty" text={t("company.logo.noFile")} />
      )}
      <div className={logoStyles.actions}>
        <button
          type="submit"
          tabIndex={0}
          className={logoStyles.primary}
          disabled={!file || applying}
        >
          {t("company.logo.apply")}
        </button>
        <button type="button" tabIndex={0} className={logoStyles.secondary} onClick={onClose}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
