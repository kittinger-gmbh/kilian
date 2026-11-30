import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import styles from "../../../components/FormDialog.module.css";
import { t, type MessageKey } from "../../../i18n/de";
import localStyles from "./CardTerminals.module.css";
import type { CardTerminalWriteResult } from "./useCardTerminals";

type SavedResult = Extract<CardTerminalWriteResult, { kind: "saved" }>;

export interface AddCardTerminalDialogProps {
  open: boolean;
  onCancel: () => void;
  /** Pairs the terminal; the dialog stays open on `invalid`, `refused` and `failed`. */
  onSubmit: (input: { name: string; pairingCode: string }) => Promise<CardTerminalWriteResult>;
  /** Paired: the caller closes the dialog and opens the details page. */
  onDone: (result: SavedResult) => void;
}

/** The code as the terminal shows it: spaces removed, uppercase. */
export function normalizePairingCode(code: string): string {
  return code.replace(/\s+/g, "").toUpperCase();
}

const CODE_ERRORS: Record<string, MessageKey> = {
  pairingCodeInvalid: "cardTerminals.error.pairingCodeInvalid",
};

const DIALOG_ERRORS: Record<string, MessageKey> = {
  terminalOffline: "cardTerminals.error.terminalOffline",
  serviceUnavailable: "cardTerminals.error.serviceUnavailable",
  configuration: "cardTerminals.error.configuration",
};

/** "Kartenterminal hinzufügen": the three pairing steps, then Name and Kopplungscode (ui-routes.md). */
export function AddCardTerminalDialog({
  open,
  onCancel,
  onSubmit,
  onDone,
}: AddCardTerminalDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault();
        onCancel();
      }}
    >
      {open && (
        <AddForm titleId={titleId} onCancel={onCancel} onSubmit={onSubmit} onDone={onDone} />
      )}
    </dialog>
  );
}

function AddForm({
  titleId,
  onCancel,
  onSubmit,
  onDone,
}: Pick<AddCardTerminalDialogProps, "onCancel" | "onSubmit" | "onDone"> & { titleId: string }) {
  const [name, setName] = useState("");
  const [code, setCode] = useState("");
  const [nameError, setNameError] = useState<MessageKey | null>(null);
  const [codeError, setCodeError] = useState<MessageKey | null>(null);
  const [failed, setFailed] = useState<MessageKey | null>(null);
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const nameErrorId = useId();
  const codeErrorId = useId();
  const failedId = useId();

  useEffect(() => {
    nameRef.current?.focus();
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    setFailed(null);
    const trimmed = name.trim();
    const pairingCode = normalizePairingCode(code);
    const nameMessage = trimmed === "" ? "cardTerminals.error.name.required" : null;
    const codeMessage = pairingCode === "" ? "cardTerminals.error.code.required" : null;
    setNameError(nameMessage);
    setCodeError(codeMessage);
    if (nameMessage || codeMessage) {
      (nameMessage ? nameRef.current : document.getElementById(codeErrorId + "-input"))?.focus();
      return;
    }
    setSaving(true);
    let result: CardTerminalWriteResult;
    try {
      result = await onSubmit({ name: trimmed, pairingCode });
    } catch {
      result = { kind: "failed" };
    }
    setSaving(false);
    if (result.kind === "saved") {
      onDone(result);
    } else if (result.kind === "invalid") {
      if (result.errors.name?.includes("duplicate")) {
        setNameError("cardTerminals.error.name.duplicate");
        nameRef.current?.focus();
      } else {
        setFailed("common.saveFailed");
      }
    } else if (result.kind === "refused" && CODE_ERRORS[result.code]) {
      setCodeError(CODE_ERRORS[result.code] ?? null);
      document.getElementById(codeErrorId + "-input")?.focus();
    } else if (result.kind === "refused" && DIALOG_ERRORS[result.code]) {
      setFailed(DIALOG_ERRORS[result.code] ?? "common.saveFailed");
    } else {
      setFailed("common.saveFailed");
    }
  };

  const codeInputId = `${codeErrorId}-input`;
  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t("cardTerminals.add.title")}
      </h2>
      <p className={styles.hint} id={`${titleId}-steps-label`}>
        {t("cardTerminals.add.stepsLabel")}
      </p>
      <ol className={localStyles.steps} aria-labelledby={`${titleId}-steps-label`}>
        <li>{t("cardTerminals.add.step1")}</li>
        <li>{t("cardTerminals.add.step2")}</li>
        <li>{t("cardTerminals.add.step3")}</li>
      </ol>
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("cardTerminals.field.name")}</label>
        <input
          ref={nameRef}
          id={`${titleId}-name`}
          type="text"
          autoComplete="off"
          value={name}
          aria-invalid={nameError ? true : undefined}
          aria-describedby={nameError ? nameErrorId : undefined}
          onChange={(event) => setName(event.target.value)}
        />
        {nameError && (
          <p id={nameErrorId} className={styles.error}>
            {t(nameError)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label htmlFor={codeInputId}>{t("cardTerminals.field.code")}</label>
        <input
          id={codeInputId}
          type="text"
          autoComplete="off"
          spellCheck={false}
          className={localStyles.code}
          value={code}
          aria-invalid={codeError ? true : undefined}
          aria-describedby={codeError ? codeErrorId : undefined}
          onChange={(event) => setCode(event.target.value)}
        />
        {codeError && (
          <p id={codeErrorId} className={styles.error}>
            {t(codeError)}
          </p>
        )}
      </div>
      {failed && (
        <p id={failedId} role="alert" className={styles.error}>
          {t(failed)}
        </p>
      )}
      <div className={styles.actions}>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "cardTerminals.add.submitting" : "cardTerminals.add.submit")}
        </button>
      </div>
    </form>
  );
}
