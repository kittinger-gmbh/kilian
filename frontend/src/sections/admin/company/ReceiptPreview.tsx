import { useEffect, useState } from "react";
import { t } from "../../../i18n/de";
import styles from "./ReceiptPreview.module.css";
import type { CompanyProfileInput } from "./useCompanyProfile";

/** The preview is requested this long after the last change (never per keystroke). */
export const PREVIEW_DEBOUNCE_MS = 500;

interface ReceiptPreviewProps {
  input: CompanyProfileInput;
  previewPng: (input: CompanyProfileInput) => Promise<Blob>;
}

/** The server renders a receipt only with name and address; before that the preview waits. */
function canPreview(input: CompanyProfileInput): boolean {
  return (
    input.name.trim() !== "" &&
    input.street.trim() !== "" &&
    input.postalCode.trim().length >= 3 &&
    input.town.trim() !== "" &&
    input.country.trim() !== ""
  );
}

/**
 * "Vorschau Beleg": the server renders a sample receipt from the unsaved data 500 ms after the last change. A
 * stale answer is dropped. Sticky beside the form from 1024 px.
 */
export function ReceiptPreview({ input, previewPng }: ReceiptPreviewProps) {
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const key = JSON.stringify(input);
  const ready = canPreview(input);

  useEffect(() => {
    if (!ready) return;
    let cancelled = false;
    const timer = window.setTimeout(() => {
      previewPng(input).then(
        (blob) => {
          if (cancelled) return;
          const next = URL.createObjectURL(blob);
          setFailed(false);
          setUrl((previous) => {
            if (previous) URL.revokeObjectURL(previous);
            return next;
          });
        },
        () => {
          if (!cancelled) setFailed(true);
        },
      );
    }, PREVIEW_DEBOUNCE_MS);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
    // The data are compared by their JSON, so a new object with the same values does not restart the timer.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, previewPng]);

  // The last picture stays until the next answer replaces it; it is released when the preview leaves the page.
  useEffect(
    () => () => {
      setUrl((previous) => {
        if (previous) URL.revokeObjectURL(previous);
        return null;
      });
    },
    [],
  );

  return (
    <section className={styles.preview} aria-labelledby="receipt-preview-title">
      <h2 id="receipt-preview-title" className={styles.title}>
        {t("company.preview.title")}
      </h2>
      {!ready ? (
        <p className={styles.note}>{t("company.preview.waiting")}</p>
      ) : failed ? (
        <p role="alert" className={styles.note}>
          {t("company.preview.failed")}
        </p>
      ) : url ? (
        <img className={styles.image} src={url} alt={t("company.preview.alt")} />
      ) : (
        <p className={styles.note}>{t("company.preview.waiting")}</p>
      )}
    </section>
  );
}
