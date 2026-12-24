import { useId, useRef, useState } from "react";
import { ConfirmDialog } from "../../../../components/ConfirmDialog";
import type { StatusMessage } from "../../../../components/StatusBar";
import { t } from "../../../../i18n/de";
import { refusalText } from "./fiscalTexts";
import {
  useRegisterFiscal,
  type RegisterFiscal,
  type SpecialReceiptResult,
} from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/**
 * Section "Außer Betrieb nehmen" (danger zone, design-guidelines section 3v): the stop receipt ("Schlussbeleg") behind a dialog
 * whose confirm stays disabled until the typed name equals the name of the Kassa. The stop cannot be undone, so the dialog
 * is a danger confirm. A refusal closes the dialog and goes to the status bar; a failed request keeps it open. Hidden once
 * the Kassa is stopped or not fiscalized.
 */
export function FiscalRetire({
  registerId,
  name,
  fiscal,
  onRecorded,
  onMessage,
}: {
  registerId: string;
  name: string;
  fiscal: RegisterFiscal;
  /** The stop receipt was recorded; the tab reloads and follows its print. */
  onRecorded: (result: SpecialReceiptResult) => void;
  onMessage: (message: StatusMessage) => void;
}) {
  const { recordStopReceipt } = useRegisterFiscal();
  const [open, setOpen] = useState(false);
  const [typed, setTyped] = useState("");
  const receiptId = useRef("");
  const headingId = useId();
  const fieldId = useId();

  if (fiscal.status === "stopped" || fiscal.status === "notFiscalized") {
    return null;
  }

  const close = () => {
    setOpen(false);
    setTyped("");
  };

  const openDialog = () => {
    receiptId.current = crypto.randomUUID();
    setTyped("");
    setOpen(true);
  };

  /** Resolves `true` when the dialog must stay open (the request failed and can be repeated with the same id). */
  const retire = async (): Promise<boolean> => {
    const result = await recordStopReceipt(registerId, receiptId.current, typed);
    if (result.kind === "failed") {
      return true;
    }
    close();
    if (result.kind === "saved") {
      onRecorded(result.data);
    } else {
      onMessage({
        tone: "error",
        text:
          result.kind === "refused"
            ? refusalText(result.code, result.register)
            : t("fiscal.actionFailed"),
      });
    }
    return false;
  };

  return (
    <section className={styles.dangerZone} aria-labelledby={headingId}>
      <h2 id={headingId}>{t("fiscal.retire.title")}</h2>
      <button type="button" tabIndex={0} className={styles.danger} onClick={openDialog}>
        {t("fiscal.retire.action")}
      </button>
      <ConfirmDialog
        open={open}
        title={t("fiscal.retire.dialogTitle")}
        body={
          <>
            <p>{t("fiscal.retire.dialogBody")}</p>
            <div className={styles.field}>
              <label htmlFor={fieldId}>{t("fiscal.retire.nameLabel")}</label>
              <input
                id={fieldId}
                type="text"
                autoComplete="off"
                value={typed}
                onChange={(event) => setTyped(event.target.value)}
              />
            </div>
          </>
        }
        confirmLabel={t("fiscal.retire.confirm")}
        tone="danger"
        confirmDisabled={typed !== name}
        onCancel={close}
        onConfirm={retire}
      />
    </section>
  );
}
