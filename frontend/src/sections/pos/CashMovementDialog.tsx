import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { ConflictError } from "../../api/client";
import { NumberPad } from "../../components/NumberPad";
import formStyles from "../../components/FormDialog.module.css";
import { t, type MessageKey } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import { germanDate } from "./posFormat";
import { newId } from "./newId";
import { useCashApi } from "./useCashApi";
import styles from "./CashMovementDialog.module.css";

export interface CashMovementDialogProps {
  open: boolean;
  registerId: string;
  kind: "deposit" | "withdrawal";
  onClose: () => void;
  /** The success text for the status bar, for example "Einlage 1 über 100,00 € gespeichert.". */
  onSaved: (message: string, transactionId?: string) => void;
}

/** The fields' validation messages (ui-routes.md "Deposit / withdrawal dialog"; the amount is positive, the reason 1 to 200). */
type ErrorKey = Extract<MessageKey, `pos.cash.${string}`>;

const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';
const REASON_MAX = 200;
/** The reason suggestions per kind: "Wechselgeld" for a deposit, "Bankeinzahlung" (cash taken to the bank) for a withdrawal. */
const SUGGESTIONS: Record<"deposit" | "withdrawal", MessageKey[]> = {
  deposit: ["pos.cash.reasonSuggestion.change"],
  withdrawal: ["pos.cash.reasonSuggestion.bank"],
};

/** Parses the number pad's text ("100", "12,5", "12,50") into cents; null when it is no amount. */
function parseAmountCents(text: string): number | null {
  const match = /^(\d{1,5})(?:,(\d{1,2}))?$/.exec(text);
  return match ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0")) : null;
}

/** The German text of a refusal (409) of a cash movement; the basket-less dialog keeps itself open. */
function refusalText(error: ConflictError): string {
  switch (error.code) {
    case "insufficientCash":
      return t("pos.refusal.insufficientCash", { amount: formatEuro(error.available ?? 0) });
    case "dayClosed":
      return t("pos.refusal.dayClosed");
    case "dayNotClosed":
      return t("pos.refusal.dayNotClosed", { date: error.date ? germanDate(error.date) : "" });
    case "registerInactive":
      return t("pos.refusal.registerInactive");
    case "noOpenDay":
      return t("pos.refusal.noOpenDay");
    case "idConflict":
      return t("pos.refusal.idConflict");
    default:
      return t("pos.refusal.other");
  }
}

/**
 * Deposit (Einlage) or withdrawal (Entnahme) of cash into or out of a register (`ui-routes.md` "Deposit / withdrawal
 * dialog"): the amount on the number pad, the reason with one suggestion per kind, "Speichern". Native `<dialog>`
 * like the other form dialogs; the form is mounted only while open, so every opening starts empty.
 */
export function CashMovementDialog({
  open,
  registerId,
  kind,
  onClose,
  onSaved,
}: CashMovementDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      dialog.querySelector<HTMLElement>("button")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key !== "Tab") {
      return;
    }
    const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) {
      return;
    }
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  return (
    <dialog
      ref={dialogRef}
      role="alertdialog"
      className={formStyles.dialog}
      data-density="touch"
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) {
          onClose();
        }
      }}
    >
      {open && (
        <CashMovementForm
          titleId={titleId}
          registerId={registerId}
          kind={kind}
          onClose={onClose}
          onSaved={onSaved}
        />
      )}
    </dialog>
  );
}

interface CashMovementFormProps {
  titleId: string;
  registerId: string;
  kind: "deposit" | "withdrawal";
  onClose: () => void;
  onSaved: (message: string, transactionId?: string) => void;
}

function CashMovementForm({ titleId, registerId, kind, onClose, onSaved }: CashMovementFormProps) {
  const api = useCashApi();
  const [amountText, setAmountText] = useState("");
  const [padOpen, setPadOpen] = useState(false);
  const [reason, setReason] = useState("");
  const [errors, setErrors] = useState<{ amount?: ErrorKey; reason?: ErrorKey }>({});
  const [refusal, setRefusal] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  // The id of the request in flight: reused by a retry of the same input, new for changed input.
  const attempt = useRef<{ key: string; id: string } | null>(null);
  const mounted = useRef(true);
  const reasonId = useId();
  const amountErrorId = useId();
  const reasonErrorId = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const cents = parseAmountCents(amountText);
  const amountLabel = cents !== null && cents > 0 ? formatEuro(cents / 100) : "–";

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    setRefusal(null);
    const trimmed = reason.trim();
    const next: { amount?: ErrorKey; reason?: ErrorKey } = {};
    if (cents === null || cents <= 0 || cents > 9_999_999) {
      next.amount = "pos.cash.amountInvalid";
    }
    if (trimmed === "") {
      next.reason = "pos.cash.reasonRequired";
    } else if (Array.from(trimmed).length > REASON_MAX) {
      next.reason = "pos.cash.reasonTooLong";
    }
    setErrors(next);
    if (next.amount || next.reason || cents === null) {
      return;
    }

    const input = { kind, amount: cents / 100, reason: trimmed };
    const key = JSON.stringify([registerId, input]);
    if (attempt.current?.key !== key) {
      attempt.current = { key, id: newId() };
    }
    const { id } = attempt.current;
    setSaving(true);
    try {
      const saved = await api.recordCashMovement(registerId, { id, ...input });
      if (!mounted.current) {
        return;
      }
      setSaving(false);
      const amount = formatEuro(Math.abs(Number(saved.amount)));
      const message =
        kind === "deposit"
          ? t("pos.cash.depositSaved", { number: saved.number, amount })
          : t("pos.cash.withdrawalSaved", { number: saved.number, amount });
      // A signed movement (fiscal receipt) can be printed with "Beleg drucken"; nothing is printed on its own.
      if (saved.fiscal) {
        onSaved(message, saved.id);
      } else {
        onSaved(message);
      }
      onClose();
    } catch (error) {
      if (!mounted.current) {
        return;
      }
      setSaving(false);
      if (error instanceof ConflictError) {
        setRefusal(refusalText(error));
      } else {
        setFailed(true);
      }
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={formStyles.title}>
        {t(kind === "deposit" ? "pos.cash.depositTitle" : "pos.cash.withdrawalTitle")}
      </h2>

      <div className={formStyles.field}>
        <button
          type="button"
          tabIndex={0}
          className={styles.amount}
          aria-describedby={errors.amount ? amountErrorId : undefined}
          onClick={() => setPadOpen(true)}
        >
          <span>{t("pos.cash.amount")}</span>
          <span className={styles.amountValue}>{amountLabel}</span>
        </button>
        {errors.amount && (
          <p id={amountErrorId} role="alert" className={formStyles.error}>
            {t(errors.amount)}
          </p>
        )}
      </div>

      <div className={formStyles.field}>
        <label htmlFor={reasonId}>{t("pos.cash.reason")}</label>
        <div className={styles.suggestions}>
          {SUGGESTIONS[kind].map((suggestion) => (
            <button
              key={suggestion}
              type="button"
              tabIndex={0}
              className={styles.suggestion}
              onClick={() => setReason(t(suggestion))}
            >
              {t(suggestion)}
            </button>
          ))}
        </div>
        <input
          id={reasonId}
          type="text"
          autoComplete="off"
          maxLength={REASON_MAX}
          className={styles.reason}
          value={reason}
          aria-invalid={errors.reason ? true : undefined}
          aria-describedby={errors.reason ? reasonErrorId : undefined}
          onChange={(event) => setReason(event.target.value)}
        />
        {errors.reason && (
          <p id={reasonErrorId} role="alert" className={formStyles.error}>
            {t(errors.reason)}
          </p>
        )}
      </div>

      {refusal !== null && (
        <p role="alert" className={formStyles.error}>
          {refusal}
        </p>
      )}
      {failed && (
        <p role="alert" className={formStyles.error}>
          {t("common.saveFailed")}
        </p>
      )}

      <div className={formStyles.actions}>
        <button
          type="submit"
          tabIndex={0}
          className={`${formStyles.primary} ${styles.save}`}
          disabled={saving}
        >
          {t("pos.cash.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onClose}>
          {t("common.cancel")}
        </button>
      </div>

      <NumberPad
        open={padOpen}
        title={t("pos.cash.amount")}
        value={amountText}
        onChange={setAmountText}
        onClose={() => setPadOpen(false)}
      />
    </form>
  );
}
