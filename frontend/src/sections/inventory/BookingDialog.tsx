import { useState } from "react";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import { formatSignedEuro, formatStock } from "./formatSigned";
import { runName } from "./inventoryTexts";
import type { BookingPreview, InventoryRun } from "./types";
import styles from "./InventoryDialog.module.css";

/** What the parent made of "Differenzen ausbuchen": booked closes the dialog; changed carries the new numbers. */
export type BookingOutcome =
  { kind: "booked" } | { kind: "changed"; preview: BookingPreview } | { kind: "failed" };

export interface BookingDialogProps {
  run: InventoryRun;
  /** What booking would do now (`GET …/booking-preview`). */
  preview: BookingPreview;
  /** "Differenzen ausbuchen": the parent sends the booking with the expected figures and If-Match. */
  onConfirm: () => Promise<BookingOutcome>;
  onCancel: () => void;
}

/**
 * Booking of a closed run's differences (`ConfirmDialog`, danger tone): the figures, the final sentence and the amber
 * list of articles whose stock would go negative. A `changed` outcome replaces the figures with the note to confirm again.
 */
export function BookingDialog({ run, preview: initial, onConfirm, onCancel }: BookingDialogProps) {
  const [preview, setPreview] = useState(initial);
  const [changed, setChanged] = useState(false);
  const name = runName(run);
  // The euro sentence uses plain spaces, as the text is read back as typed.
  const change = formatSignedEuro(preview.valueChange).replace(/\u00a0/g, " ");

  return (
    <ConfirmDialog
      open
      title={t("inventory.book.title", { name })}
      body={
        <>
          <p className={styles.text}>
            {preview.articleCount === 1
              ? t("inventory.book.summary.one", { change })
              : t("inventory.book.summary", { count: preview.articleCount, change })}
          </p>
          <p className={styles.text}>{t("inventory.book.final")}</p>
          {preview.negativeStock.length > 0 && (
            <div className={styles.warning}>
              <p>{t("inventory.book.negative", { location: run.location.name })}</p>
              <ul>
                {preview.negativeStock.map((item) => (
                  <li key={item.article.id}>
                    {t("inventory.book.negative.item", {
                      article: item.article.name,
                      stock: formatStock(item.lowestStock),
                    })}
                  </li>
                ))}
              </ul>
            </div>
          )}
          {changed && <p className={styles.note}>{t("inventory.book.changed")}</p>}
        </>
      }
      confirmLabel={t("inventory.book.confirm")}
      tone="danger"
      onCancel={onCancel}
      onConfirm={async () => {
        const outcome = await onConfirm();
        if (outcome.kind === "changed") {
          setPreview(outcome.preview);
          setChanged(true);
          return false;
        }
        return outcome.kind === "failed";
      }}
    />
  );
}
