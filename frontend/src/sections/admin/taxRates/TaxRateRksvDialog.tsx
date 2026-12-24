import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import type { TaxRateSubmitResult } from "./TaxRateFormDialog";
import { formatPercentage } from "./formatPercentage";
import { RKSV_OPTIONS, rksvLabel, type RksvCategory } from "./rksv";

export interface TaxRateRksvDialogProps {
  /** The rate being changed; `null` while the dialog is closed. */
  rate: { percentage: number; rksvCategory?: RksvCategory | null } | null;
  /** Called on cancel/Esc and after a successful save. */
  onClose: () => void;
  onSubmit: (category: RksvCategory) => Promise<TaxRateSubmitResult>;
}

const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

type RksvErrorKey = Extract<MessageKey, `taxRates.error.rksvCategory.${string}`>;

function serverRksvError(errors: Record<string, string[]>): RksvErrorKey | null {
  const code = errors.rksvCategory?.find((c) => c === "required" || c === "invalidValue");
  return code ? (`taxRates.error.rksvCategory.${code}` as RksvErrorKey) : null;
}

/**
 * Native `<dialog>` for setting or changing the RKSV category of an existing tax rate (feature 012). Nothing else of a rate is
 * ever changed. Same shell as the add dialog (section 3t of the design guidelines).
 */
export function TaxRateRksvDialog({ rate, onClose, onSubmit }: TaxRateRksvDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();
  const open = rate !== null;

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      dialog.querySelector<HTMLElement>('[role="combobox"], button')?.focus();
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
      className={styles.dialog}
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
      {rate && <RksvForm titleId={titleId} rate={rate} onCancel={onClose} onSubmit={onSubmit} />}
    </dialog>
  );
}

interface RksvFormProps {
  titleId: string;
  rate: { percentage: number; rksvCategory?: RksvCategory | null };
  onCancel: () => void;
  onSubmit: (category: RksvCategory) => Promise<TaxRateSubmitResult>;
}

/** Mounted only while the dialog is open, so every opening starts with the rate's current category. */
function RksvForm({ titleId, rate, onCancel, onSubmit }: RksvFormProps) {
  const [rksv, setRksv] = useState<RksvCategory | null>(rate.rksvCategory ?? null);
  const [rksvError, setRksvError] = useState<RksvErrorKey | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  const mounted = useRef(true);
  const selectId = `${titleId}-rksv`;
  const labelId = useId();
  const hintId = useId();
  const errorId = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    if (rksv === null) {
      setRksvError("taxRates.error.rksvCategory.required");
      queueMicrotask(() => document.getElementById(selectId)?.focus());
      return;
    }
    if (rksv === (rate.rksvCategory ?? null)) {
      // Nothing to write.
      onCancel();
      return;
    }
    setSaving(true);
    let result: TaxRateSubmitResult;
    try {
      result = await onSubmit(rksv);
    } catch {
      result = { kind: "failed" };
    }
    if (!mounted.current) {
      return;
    }
    setSaving(false);
    if (result.kind === "saved") {
      onCancel();
      return;
    }
    const fromServer = result.kind === "invalid" ? serverRksvError(result.errors) : null;
    if (fromServer) {
      setRksvError(fromServer);
      queueMicrotask(() => document.getElementById(selectId)?.focus());
    } else {
      setFailed(true);
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t("taxRates.rksvForm.title", { name: formatPercentage(rate.percentage) })}
      </h2>
      <div className={styles.field}>
        <label id={labelId} htmlFor={selectId}>
          {t("taxRates.form.rksvCategory")}
        </label>
        <SearchableSelect
          id={selectId}
          label={t("taxRates.form.rksvCategory")}
          labelledBy={labelId}
          placeholder={t("taxRates.form.rksvCategoryChoose")}
          value={rksv ?? ""}
          invalid={rksvError !== null}
          describedBy={rksvError ? `${hintId} ${errorId}` : hintId}
          options={RKSV_OPTIONS.map(({ value, letter }) => ({ value, label: rksvLabel(letter) }))}
          onChange={(value) => {
            setRksv(RKSV_OPTIONS.find((option) => option.value === value)?.value ?? null);
            setRksvError(null);
          }}
        />
        <p id={hintId} className={styles.hint}>
          {t("taxRates.rksvForm.hint")}
        </p>
        {rksvError && (
          <p id={errorId} className={styles.error}>
            {t(rksvError)}
          </p>
        )}
      </div>
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "taxRates.form.saving" : "taxRates.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
