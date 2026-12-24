import { useEffect, useRef, useState } from "react";
import { ConflictError } from "../../api/client";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import formStyles from "../../components/FormDialog.module.css";
import { t, type MessageKey } from "../../i18n/de";
import { newId } from "./newId";
import { useCashApi, type SpecialReceiptResult } from "./useCashApi";

export interface NullReceiptDialogProps {
  open: boolean;
  registerId: string;
  onClose: () => void;
  /** The null receipt is recorded; its print is followed by the caller. */
  onSaved: (result: SpecialReceiptResult) => void;
}

/** The German text of a refusal (409) of a null receipt (ui-routes.md "Nullbeleg"). */
function refusalText(error: ConflictError): string {
  switch (error.code) {
    case "notFiscalized":
    case "startReceiptMissing":
    case "registerStopped":
      return t(`pos.refusal.${error.code}` as MessageKey);
    case "cardPaymentRunning":
      return t("fiscal.refusal.cardPaymentRunning");
    default:
      return t("pos.refusal.other");
  }
}

/**
 * "Nullbeleg erstellen?" (ui-routes.md "Kassa: sales screen"): a confirmation that checks the signature unit and the
 * printer without booking money. The id is created when the dialog opens and reused by a retry, so a repeated request
 * records one receipt. A refusal or a failed request keeps the dialog open with its text.
 */
export function NullReceiptDialog({ open, registerId, onClose, onSaved }: NullReceiptDialogProps) {
  const api = useCashApi();
  const [error, setError] = useState<string | null>(null);
  const attempt = useRef("");

  useEffect(() => {
    if (open) {
      attempt.current = newId();
    }
  }, [open]);

  const confirm = async (): Promise<boolean> => {
    setError(null);
    try {
      const result = await api.recordNullReceipt(registerId, attempt.current);
      onSaved(result);
      return false;
    } catch (failure) {
      if (failure instanceof ConflictError) {
        setError(refusalText(failure));
      } else {
        setError(t("fiscal.actionFailed"));
      }
      return true;
    }
  };

  return (
    <ConfirmDialog
      open={open}
      title={t("pos.nullReceipt.title")}
      body={
        <>
          <p>{t("pos.nullReceipt.body")}</p>
          {error && (
            <p role="alert" className={formStyles.error}>
              {error}
            </p>
          )}
        </>
      }
      confirmLabel={t("pos.nullReceipt.confirm")}
      tone="accent"
      onCancel={() => {
        setError(null);
        onClose();
      }}
      onConfirm={confirm}
    />
  );
}
