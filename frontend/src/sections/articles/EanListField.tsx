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
  /** The checked main EAN; null when the list is empty. */
  mainEan: string | null;
}

interface EanListFieldProps extends Omit<EanListValue, "mainEan"> {
  /** The stored main EAN; when it is not in the list the first EAN counts as main. */
  mainEan?: string | null;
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
  mainEan = null,
  onChange,
  serverError = null,
  inputRef,
}: EanListFieldProps) {
  const baseId = useId();
  const idOf = (suffix: string) => `${baseId}-${suffix}`;
  const [draft, setDraft] = useState("");
  const [clientError, setClientError] = useState<EanFieldError | null>(null);
  /** The "Neue Haupt-EAN" text; it stays until the list changes again. */
  const [announcement, setAnnouncement] = useState<string | null>(null);
  const ownInput = useRef<HTMLInputElement>(null);
  const input = inputRef ?? ownInput;

  const error = clientError ?? serverError;
  const hasCustom = generateCustomEan || eans.some(isCustom);
  const main = mainEan !== null && eans.includes(mainEan) ? mainEan : (eans[0] ?? null);
  // The main EAN first, then the others in the order they were added.
  const sorted = main === null ? eans : [main, ...eans.filter((ean) => ean !== main)];
  const showRadios = eans.length >= 2;

  const change = (next: EanListValue) => {
    setClientError(null);
    setAnnouncement(null);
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
    change({ eans: [...eans, ean], generateCustomEan, mainEan: main ?? ean });
  };

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    // A scanner ends its input with Enter: add the EAN and keep the form from submitting.
    if (event.key === "Enter") {
      event.preventDefault();
      add();
    }
  };

  const remove = (ean: string) => {
    const remaining = eans.filter((listed) => listed !== ean);
    const next = ean === main ? (remaining[0] ?? null) : main;
    change({ eans: remaining, generateCustomEan, mainEan: next });
    if (ean === main && next !== null) {
      setAnnouncement(t("articles.ean.main.changed", { ean: formatForDisplay(next) }));
    }
    input.current?.focus();
  };

  const removePlaceholder = () => {
    change({ eans, generateCustomEan: false, mainEan: main });
    input.current?.focus();
  };

  const generate = () => {
    if (hasCustom) return;
    if (eans.length >= MAX_EANS)
      return setClientError({ kind: "text", key: "articles.ean.error.tooMany" });
    change({ eans, generateCustomEan: true, mainEan: main });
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
        <fieldset className={styles.group}>
          {showRadios && (
            <legend className={styles.visuallyHidden}>{t("articles.ean.main.legend")}</legend>
          )}
          <ul className={styles.list}>
            {sorted.map((ean) => (
              <li key={ean} className={styles.item}>
                {showRadios && (
                  <input
                    type="radio"
                    className={styles.radio}
                    name={idOf("main")}
                    aria-label={t("articles.ean.main.radio", { ean: formatForDisplay(ean) })}
                    checked={ean === main}
                    onChange={() => change({ eans, generateCustomEan, mainEan: ean })}
                  />
                )}
                <span className={styles.code}>{formatForDisplay(ean)}</span>
                {ean === main && (
                  <span className={styles.badge}>{t("articles.ean.main.badge")}</span>
                )}
                {isCustom(ean) && <span className={styles.badge}>{t("articles.ean.custom")}</span>}
                <RowActionButton
                  label={t("articles.ean.remove", { ean })}
                  tone="danger"
                  icon={<TrashIcon size={20} />}
                  onClick={() => remove(ean)}
                />
              </li>
            ))}
            {generateCustomEan && (
              <li className={styles.item}>
                <span className={styles.pending}>{t("articles.ean.pending")}</span>
                {main === null && (
                  <span className={styles.badge}>{t("articles.ean.main.pending")}</span>
                )}
                <RowActionButton
                  label={t("articles.ean.removePending")}
                  tone="danger"
                  icon={<TrashIcon size={20} />}
                  onClick={removePlaceholder}
                />
              </li>
            )}
          </ul>
        </fieldset>
      )}
      {announcement && (
        <p role="status" className={styles.hint}>
          {announcement}
        </p>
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
