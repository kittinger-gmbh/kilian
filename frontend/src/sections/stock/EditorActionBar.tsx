import { PrinterIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import type { AutosaveStatus } from "./useAutosave";
import styles from "./MovementEditorPage.module.css";

export interface EditorActionBarProps {
  status: AutosaveStatus;
  onRetry: () => void;
  /** The bulk print is offered (a delivery, with the permission). */
  canPrintAll: boolean;
  printAllDisabled: boolean;
  /** Why printing is not possible; also the description of the print button. */
  printHint: string | null;
  printHintId: string;
  onPrintAll: () => void;
  /** A stored draft can be discarded. */
  canDiscard: boolean;
  onDiscard: () => void;
  finalizeDisabled: boolean;
  /** What is still missing for "Abschließen"; described by the button. */
  finalizeHint: string | null;
  finalizeHintId: string;
  onFinalize: () => void;
}

/** The sticky bar: the autosave status and the actions "Alle Etiketten drucken", "Verwerfen" and "Abschließen" with their hints. */
export function EditorActionBar(props: EditorActionBarProps) {
  const { status, canPrintAll, printHint, finalizeHint } = props;
  return (
    <div className={styles.actionBar} data-sticky-bar="">
      <div role="status" className={styles.autosave} data-status={status}>
        {status === "saving" && t("stock.autosave.saving")}
        {status === "saved" && t("stock.autosave.saved")}
        {status === "error" && (
          <>
            <span>{t("stock.autosave.error")}</span>
            <button type="button" tabIndex={0} className={styles.retry} onClick={props.onRetry}>
              {t("stock.autosave.retry")}
            </button>
          </>
        )}
      </div>
      <div className={styles.finalizeGroup}>
        <div className={styles.actions}>
          {canPrintAll && (
            <button
              type="button"
              tabIndex={0}
              className={styles.printAll}
              disabled={props.printAllDisabled}
              aria-describedby={printHint ? props.printHintId : undefined}
              onClick={props.onPrintAll}
            >
              <PrinterIcon size={20} />
              {t("labels.bulk.action")}
            </button>
          )}
          {props.canDiscard && (
            <button type="button" tabIndex={0} className={styles.discard} onClick={props.onDiscard}>
              {t("stock.action.discard")}
            </button>
          )}
          <button
            type="button"
            tabIndex={0}
            className={styles.finalize}
            disabled={props.finalizeDisabled}
            aria-describedby={finalizeHint !== null ? props.finalizeHintId : undefined}
            onClick={props.onFinalize}
          >
            {t("stock.action.finalize")}
          </button>
        </div>
        {canPrintAll && printHint && (
          <p id={props.printHintId} className={styles.finalizeHint}>
            {printHint}
          </p>
        )}
        {finalizeHint !== null && (
          <p id={props.finalizeHintId} className={styles.finalizeHint}>
            {finalizeHint}
          </p>
        )}
      </div>
    </div>
  );
}
