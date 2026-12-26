import { useId, useRef, useState, type FormEvent } from "react";
import formStyles from "../../components/FormDialog.module.css";
import { useDialogShell } from "../../components/useDialogShell";
import { t } from "../../i18n/de";
import { MAX_UNIT_PRICE_CENTS } from "./basketReducer";

/**
 * The price of a commission article without a stored one (feature 017, US3): a text field, so that a wrong value gets a
 * message at the field (research R9). Also corrects an entered price from the basket.
 */
export interface PriceDialogProps {
  open: boolean;
  /** The article the price is for. */
  name: string;
  /** The price of the line that is corrected; a new price starts empty. */
  initialCents?: number;
  /** A further refusal of an otherwise valid price; the text is shown at the field. */
  check?: (cents: number) => string | null;
  onApply: (cents: number) => void;
  /** "Abbrechen" and Escape. */
  onClose: () => void;
}

export function PriceDialog({ open, onClose, ...content }: PriceDialogProps) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);
  return (
    <dialog {...dialogProps} className={formStyles.dialog} data-density="touch">
      {/* Mounted per opening: every opening starts from the price it is given. */}
      {open && <Content titleId={titleId} onClose={onClose} {...content} />}
    </dialog>
  );
}

/** A typed price in cents (comma or point, at most two decimals), or null when it is no price from 0,01 to 99.999,99. */
function parsePriceCents(text: string): number | null {
  const match = /^(\d+)(?:[.,](\d{1,2}))?$/.exec(text);
  if (!match) {
    return null;
  }
  const cents = Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0"));
  return cents >= 1 && cents <= MAX_UNIT_PRICE_CENTS ? cents : null;
}

function Content({
  titleId,
  name,
  initialCents,
  check,
  onApply,
  onClose,
}: Omit<PriceDialogProps, "open"> & { titleId: string }) {
  const [text, setText] = useState(
    initialCents === undefined ? "" : (initialCents / 100).toFixed(2).replace(".", ","),
  );
  const [error, setError] = useState<string | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const inputId = useId();
  const nameId = useId();
  const errorId = useId();

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const typed = text.trim();
    const cents = parsePriceCents(typed);
    const message =
      typed === ""
        ? t("pos.price.required")
        : cents === null
          ? t("pos.price.invalid")
          : (check?.(cents) ?? null);
    if (message === null && cents !== null) {
      onApply(cents);
      return;
    }
    setError(message);
    // The next typing replaces the refused value, for example the digits of a scanner.
    inputRef.current?.focus();
    inputRef.current?.select();
  };

  return (
    <form noValidate onSubmit={submit}>
      <h2 id={titleId} className={formStyles.title}>
        {t("pos.price.title")}
      </h2>
      <p id={nameId}>{name}</p>
      <div className={formStyles.field}>
        <label htmlFor={inputId}>{t("pos.price.field")}</label>
        <input
          ref={inputRef}
          id={inputId}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          data-touch="primary"
          value={text}
          aria-invalid={error !== null}
          aria-describedby={error === null ? nameId : errorId}
          onFocus={(event) => event.target.select()}
          onChange={(event) => {
            setText(event.target.value);
            setError(null);
          }}
        />
        {error !== null && (
          <p id={errorId} role="alert" className={formStyles.error}>
            {error}
          </p>
        )}
      </div>
      <div className={formStyles.actions}>
        <button type="button" tabIndex={0} onClick={onClose}>
          {t("common.cancel")}
        </button>
        <button type="submit" tabIndex={0} className={formStyles.primary}>
          {t("pos.price.apply")}
        </button>
      </div>
    </form>
  );
}
