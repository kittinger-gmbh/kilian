import { useId, useRef, useState, type KeyboardEvent, type RefObject } from "react";
import { Link } from "react-router";
import { RowActionButton } from "../../components/RowActionButton";
import { CameraScanButton } from "../../components/camera/CameraScanButton";
import { TrashIcon } from "../../components/Icons";
import { t, type MessageKey } from "../../i18n/de";
import { formatForDisplay, isCustom, normalise, validate, type EanValidation } from "./ean";
import styles from "./EanListField.module.css";

/** The most EANs one article carries (the server refuses more). */
const MAX_EANS = 20;

const VALIDATION_KEYS: Record<Exclude<EanValidation, "valid">, MessageKey> = {
  invalidFormat: "articles.ean.error.format",
  invalidLength: "articles.ean.error.length",
  invalidCheckDigit: "articles.ean.error.checkDigit",
};

/** A refusal of the EAN list: a text at the field, or an EAN that another article already carries. */
export type EanFieldError =
  | { kind: "text"; key: MessageKey }
  | {
      kind: "assigned";
      ean: string;
      article: { id: string; name: string };
    };

export interface EanListValue {
  eans: string[];
  generateCustomEan: boolean;
}

interface EanListFieldProps extends EanListValue {
  onChange: (next: EanListValue) => void;
  /** A refusal from the server; it stays until the list changes. */
  serverError?: EanFieldError | null;
  /** Focus target for the form (after a server refusal); the field keeps its own when omitted. */
  inputRef?: RefObject<HTMLInputElement | null>;
}

/** The text of an "assigned" refusal with the article name as a link to its details. */
function AssignedText({ error }: { error: Extract<EanFieldError, { kind: "assigned" }> }) {
  // The name is cut out of the sentence so it can be rendered as a link.
  const [before, after] = t("articles.ean.error.assigned", {
    ean: error.ean,
    name: "\u0001",
  }).split("\u0001");
  return (
    <>
      {before}
      <Link to={`/artikelverwaltung/artikel/${error.article.id}`}>{error.article.name}</Link>
      {after}
    </>
  );
}

/**
 * The EAN list of an article: an input that adds an EAN (Enter or "Hinzufügen"), the EANs as
 * printed with a remove button each, and "Eigene EAN erzeugen" for the system-made custom EAN,
 * which is only a placeholder until the server assigns it on save.
 */
export function EanListField({
  eans,
  generateCustomEan,
  onChange,
  serverError = null,
  inputRef,
}: EanListFieldProps) {
  const baseId = useId();
  const idOf = (suffix: string) => `${baseId}-${suffix}`;
  const [draft, setDraft] = useState("");
  const [clientError, setClientError] = useState<EanFieldError | null>(null);
  const ownInput = useRef<HTMLInputElement>(null);
  const input = inputRef ?? ownInput;

  const error = clientError ?? serverError;
  const hasCustom = generateCustomEan || eans.some(isCustom);
  // Custom EANs first, then ascending, as the server returns them.
  const sorted = [...eans].sort(
    (a, b) => Number(isCustom(b)) - Number(isCustom(a)) || a.localeCompare(b),
  );

  const change = (next: EanListValue) => {
    setClientError(null);
    onChange(next);
  };

  /** Adds what is typed (or a camera code); a refusal keeps the text in the field. */
  const add = (typed: string = draft) => {
    const text = typed.trim();
    if (text === "") return;
    const refuse = (key: MessageKey) => setClientError({ kind: "text", key });
    const check = validate(text);
    if (check !== "valid") return refuse(VALIDATION_KEYS[check]);
    const ean = normalise(text);
    if (eans.includes(ean)) return refuse("articles.ean.error.duplicate");
    if (eans.length + (generateCustomEan ? 1 : 0) >= MAX_EANS) {
      return refuse("articles.ean.error.tooMany");
    }
    if (isCustom(ean) && hasCustom) return refuse("articles.ean.error.customLimit");
    setDraft("");
    change({ eans: [...eans, ean], generateCustomEan });
  };

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    // A scanner ends its input with Enter: add the EAN and keep the form from submitting.
    if (event.key === "Enter") {
      event.preventDefault();
      add();
    }
  };

  const remove = (ean: string) => {
    change({ eans: eans.filter((listed) => listed !== ean), generateCustomEan });
    input.current?.focus();
  };

  const removePlaceholder = () => {
    change({ eans, generateCustomEan: false });
    input.current?.focus();
  };

  const generate = () => {
    if (hasCustom) return;
    if (eans.length >= MAX_EANS)
      return setClientError({ kind: "text", key: "articles.ean.error.tooMany" });
    change({ eans, generateCustomEan: true });
  };

  const errorId = idOf("error");
  const hintId = idOf("generate-hint");

  return (
    <div className={styles.field}>
      <label htmlFor={idOf("input")}>{t("articles.ean.label")}</label>
      <div className={styles.row}>
        <input
          ref={input}
          id={idOf("input")}
          type="text"
          inputMode="numeric"
          autoComplete="off"
          placeholder={t("articles.ean.placeholder")}
          value={draft}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          onChange={(event) => {
            setDraft(event.target.value);
            setClientError(null);
          }}
          onKeyDown={onKeyDown}
        />
        <CameraScanButton
          mode="once"
          onCode={(digits) => {
            // The same path as typing the digits and pressing "Hinzufügen".
            setDraft(digits);
            add(digits);
          }}
          onClose={() => input.current?.focus()}
        />
        <button
          type="button"
          className={styles.outline}
          onClick={() => {
            add();
            // Focus stays in the field for the next EAN (contracts/ui-routes.md, "Accessibility").
            input.current?.focus();
          }}
        >
          {t("articles.ean.add")}
        </button>
      </div>
      {error && (
        <p id={errorId} role="alert" className={styles.error}>
          {error.kind === "assigned" ? <AssignedText error={error} /> : t(error.key)}
        </p>
      )}
      {sorted.length === 0 && !generateCustomEan ? (
        <p className={styles.hint}>{t("articles.ean.empty")}</p>
      ) : (
        <ul className={styles.list}>
          {generateCustomEan && (
            <li className={styles.item}>
              <span className={styles.pending}>{t("articles.ean.pending")}</span>
              <RowActionButton
                label={t("articles.ean.removePending")}
                tone="danger"
                icon={<TrashIcon size={20} />}
                onClick={removePlaceholder}
              />
            </li>
          )}
          {sorted.map((ean) => (
            <li key={ean} className={styles.item}>
              <span className={styles.code}>{formatForDisplay(ean)}</span>
              {isCustom(ean) && <span className={styles.badge}>{t("articles.ean.custom")}</span>}
              <RowActionButton
                label={t("articles.ean.remove", { ean })}
                tone="danger"
                icon={<TrashIcon size={20} />}
                onClick={() => remove(ean)}
              />
            </li>
          ))}
        </ul>
      )}
      <div className={styles.generate}>
        <button
          type="button"
          className={styles.outline}
          disabled={hasCustom}
          aria-describedby={hasCustom ? hintId : undefined}
          onClick={generate}
        >
          {t("articles.ean.generate")}
        </button>
        {hasCustom && (
          <p id={hintId} className={styles.hint}>
            {t("articles.ean.generate.hasCustom")}
          </p>
        )}
      </div>
    </div>
  );
}
