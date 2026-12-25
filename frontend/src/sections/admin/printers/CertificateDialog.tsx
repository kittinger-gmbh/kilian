import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
/**
 * The outcomes of a certificate upload that the dialog knows: `invalid` carries the codes under `certificate`,
 * `unavailable` is 503. Printers (`CertificateWriteResult`) fit.
 */
export type CertificateSubmitResult =
  | { kind: "saved" }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "unavailable" }
  | { kind: "failed" };

export interface CertificateDialogProps<R extends CertificateSubmitResult> {
  open: boolean;
  /** Renewal: the warning that the installation stops working is shown above the buttons. */
  renewal: boolean;
  onCancel: () => void;
  /** Uploads the base64 of the chosen `.cer` file. */
  onSubmit: (certificate: string) => Promise<R>;
  /** Saved, conflict or gone: the caller closes the dialog and shows the outcome. */
  onDone: (result: Exclude<R, { kind: "invalid" | "unavailable" | "failed" }>) => void;
  /** The texts of the refusal codes; the printer's by default (feature 011). */
  refusals?: Readonly<Record<string, MessageKey>>;
  /** The warning above the buttons when renewing; the printer's by default. */
  renewWarning?: MessageKey;
}

/** The refusal codes of the certificate upload (data-model.md, validation codes) with their texts (ui-routes.md). */
export const PRINTER_REFUSALS: Readonly<Record<string, MessageKey>> = {
  certificateInvalid: "printers.certificate.error.invalid",
  certificateExpired: "printers.certificate.error.expired",
  certificateWrongPrinter: "printers.certificate.error.wrongPrinter",
  certificateTooLong: "printers.certificate.error.tooLong",
  certificateInUse: "printers.certificate.error.inUse",
};

/** The file as base64 (without the data URL prefix). */
function readBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = String(reader.result ?? "");
      resolve(result.slice(result.indexOf(",") + 1));
    };
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });
}

/** "Zertifikat hochladen" / "Zugang erneuern": one `.cer` file, every refusal as one text (design guidelines 3q). */
export function CertificateDialog<R extends CertificateSubmitResult>({
  open,
  renewal,
  onCancel,
  onSubmit,
  onDone,
  refusals = PRINTER_REFUSALS,
  renewWarning = "printers.certificate.renewWarning",
}: CertificateDialogProps<R>) {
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
        <CertificateForm
          titleId={titleId}
          renewal={renewal}
          onCancel={onCancel}
          onSubmit={onSubmit}
          onDone={onDone}
          refusals={refusals}
          renewWarning={renewWarning}
        />
      )}
    </dialog>
  );
}

function CertificateForm<R extends CertificateSubmitResult>({
  titleId,
  renewal,
  onCancel,
  onSubmit,
  onDone,
  refusals,
  renewWarning,
}: Omit<CertificateDialogProps<R>, "open" | "refusals" | "renewWarning"> & {
  titleId: string;
  refusals: Readonly<Record<string, MessageKey>>;
  renewWarning: MessageKey;
}) {
  const [file, setFile] = useState<File | null>(null);
  const [errors, setErrors] = useState<MessageKey[]>([]);
  const [saving, setSaving] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const errorId = useId();

  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    if (!file) {
      setErrors(["printers.certificate.noFile"]);
      inputRef.current?.focus();
      return;
    }
    setErrors([]);
    setSaving(true);
    let result: R | { kind: "failed" };
    try {
      result = await onSubmit(await readBase64(file));
    } catch {
      result = { kind: "failed" };
    }
    setSaving(false);
    if (result.kind === "saved" || result.kind === "conflict" || result.kind === "gone") {
      onDone(result as Exclude<R, { kind: "invalid" | "unavailable" | "failed" }>);
      return;
    }
    if (result.kind === "unavailable") {
      setErrors(["printers.certificate.error.entra"]);
    } else if (result.kind === "invalid") {
      const messages = ((result as { errors: Record<string, string[]> }).errors.certificate ?? [])
        .map((code) => refusals[code])
        .filter((key): key is MessageKey => key !== undefined);
      setErrors(messages.length > 0 ? messages : ["printers.saveFailed"]);
    } else {
      setErrors(["printers.saveFailed"]);
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t("printers.certificate.dialog.title")}
      </h2>
      {renewal && <p className={styles.hint}>{t(renewWarning)}</p>}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-file`}>{t("printers.certificate.file")}</label>
        <input
          ref={inputRef}
          id={`${titleId}-file`}
          type="file"
          accept=".cer"
          aria-invalid={errors.length > 0 ? true : undefined}
          aria-describedby={errors.length > 0 ? errorId : undefined}
          onChange={(event) => setFile(event.target.files?.[0] ?? null)}
        />
      </div>
      {errors.map((key) => (
        <p key={key} id={errorId} role="alert" className={styles.error}>
          {t(key)}
        </p>
      ))}
      <div className={styles.actions}>
        <button tabIndex={0} type="submit" className={styles.primary} disabled={saving}>
          {t("printers.certificate.upload")}
        </button>
        <button tabIndex={0} type="button" onClick={onCancel}>
          {t("printers.action.cancel")}
        </button>
      </div>
    </form>
  );
}
