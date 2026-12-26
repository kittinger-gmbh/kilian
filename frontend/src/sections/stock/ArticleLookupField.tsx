import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { CameraScanButton } from "../../components/camera/CameraScanButton";
import { SearchIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { normalise, validate } from "../../lib/ean";
import { CreateArticlePrompt, type ArticlePrefill } from "./CreateArticlePrompt";
import { LookupPreviewDialog } from "./LookupPreviewDialog";
import type { ArticleLookupResult, LookupArticle } from "./types";
import styles from "./ArticleLookupField.module.css";

/** Placeholder for the article name inside the "other vendor" text; split out so the name can be a link. */
const NAME_MARK = "\u0001";

/** Shortest text for a text lookup (change plan C14). */
const MIN_TEXT_LENGTH = 3;

export interface ArticleLookupFieldProps {
  /** One lookup per Enter; the editor sends its vendor (delivery) or location (transfer, correction). `text` forces the text search. */
  onLookup: (input: string, mode?: "text") => Promise<ArticleLookupResult>;
  /** The article to add: an EAN hit, or the one chosen in the preview. The field is cleared. */
  onAdd: (article: LookupArticle) => void;
  /** Deliveries only: offers a new article for a miss. The prefill is the EAN, or the name or manufacturer number that was searched. */
  onCreate?: (prefill: ArticlePrefill) => void;
  /** The vendor's name for the create prompt. */
  vendorName?: string;
  /**
   * Reactivates a deactivated article that was chosen (change plan C13); resolves `true` when it is active now, `false` when that
   * failed. Absent for people who may not change article status: a deactivated article then cannot be added.
   */
  onReactivate?: (article: LookupArticle) => Promise<boolean>;
  /** Which stock the preview shows: the total, or the stock at the chosen location. */
  stockOf: "total" | "location";
  /** While set, the field is disabled and this text says why. */
  disabledReason?: string;
  /** Moves the focus here on mount (once the header is complete). */
  autoFocus?: boolean;
}

/** A miss offering the create prompt: `input` is the EAN (normalised) for `ean`, otherwise what was typed. */
type Missing = { input: string; ean: boolean } | null;
type Preview = { input: string; matches: LookupArticle[]; matchCount: number } | null;

/**
 * The article lookup of the movement editors (research R10, ui-routes "Movement editor" item 3). Enter starts the lookup and
 * nothing else; the result decides: an EAN hit is added, text hits open the preview, a miss offers the create prompt (delivery)
 * or says so inline. An EAN with a wrong check digit is an inline error, as is an article of another vendor (with a link).
 */
export function ArticleLookupField({
  onLookup,
  onAdd,
  onCreate,
  vendorName = "",
  onReactivate,
  stockOf,
  disabledReason,
  autoFocus = false,
}: ArticleLookupFieldProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const inputId = useId();
  const hintId = useId();
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: "status" | "alert"; text: ReactNode } | null>(
    null,
  );
  const [preview, setPreview] = useState<Preview>(null);
  const [missing, setMissing] = useState<Missing>(null);
  const [inactive, setInactive] = useState<LookupArticle | null>(null);
  const disabled = disabledReason !== undefined;

  useEffect(() => {
    if (autoFocus) inputRef.current?.focus();
  }, [autoFocus]);

  const notFound = (input: string, ean?: string) => {
    if (onCreate) {
      setMissing(ean ? { input: ean, ean: true } : { input, ean: false });
    } else {
      setMessage({ tone: "status", text: t("stock.lookup.none") });
    }
  };

  /** An article was chosen: an active one is added, a deactivated one needs the reactivation prompt (C13) or cannot be added. */
  const choose = (article: LookupArticle) => {
    // Commission goods have no stock: deliveries, transfers and corrections refuse them, and say why (feature 017, FR-016).
    if (article.isCommission) {
      setMessage({ tone: "alert", text: t("stock.lookup.commission", { name: article.name }) });
    } else if (article.isActive) {
      onAdd(article);
      setText("");
    } else if (onReactivate) {
      setInactive(article);
    } else {
      setMessage({ tone: "alert", text: t("stock.lookup.inactive", { name: article.name }) });
    }
  };

  const reactivate = async (): Promise<boolean> => {
    if (!inactive || !onReactivate) return false;
    if (!(await onReactivate(inactive))) return true;
    const article = { ...inactive, isActive: true };
    setInactive(null);
    onAdd(article);
    setText("");
    return false;
  };

  /** One lookup; `text` forces the text search (the EAN dialog's "search by name or manufacturer number"). */
  const search = async (input: string, mode?: "text") => {
    setBusy(true);
    setMessage(null);
    let result: ArticleLookupResult;
    try {
      result = await (mode ? onLookup(input, mode) : onLookup(input));
    } catch {
      setBusy(false);
      setMessage({ tone: "alert", text: t("stock.lookup.failed") });
      return;
    }
    setBusy(false);

    if (result.kind === "invalidEan") {
      // A wrong check digit is not searched and offers no create prompt: the text stays to be corrected.
      setMessage({ tone: "alert", text: t("stock.lookup.invalidEan", { input }) });
      return;
    }

    if (result.kind === "ean") {
      const ean = normalise(input);
      if (result.match) {
        choose(result.match);
      } else if (result.otherVendor) {
        setMessage({ tone: "alert", text: otherVendorText(result.otherVendor, { ean }) });
      } else {
        notFound(input, ean);
      }
      return;
    }

    // Commission goods are not offered in the preview (FR-016); a search that hits only them says why.
    const all = result.matches ?? [];
    const offered = all.filter((article) => !article.isCommission);
    const hidden = all.length - offered.length;
    if (offered.length > 0) {
      setPreview({
        input,
        matches: offered,
        matchCount: Number(result.matchCount ?? all.length) - hidden,
      });
    } else if (all.length > 0) {
      choose(all[0]!);
    } else {
      notFound(input);
    }
  };

  const run = (typed?: string) => {
    const input = (typed ?? text).trim();
    if (input === "" || disabled || busy) return;
    // A text lookup needs 3 characters (C14); an EAN, valid or not, is looked at by the server.
    const ean = ["valid", "invalidCheckDigit"].includes(validate(input));
    if (!ean && input.length < MIN_TEXT_LENGTH) {
      setMessage({ tone: "alert", text: t("stock.lookup.tooShort") });
      return;
    }
    void search(input);
  };

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter") {
      // Enter only looks up: the field is never part of a form submit.
      event.preventDefault();
      run();
    }
  };

  /** A camera code takes the same path as typing it and pressing Enter. */
  const onCameraCode = (digits: string) => {
    setText(digits);
    run(digits);
  };

  const otherVendorText = (article: LookupArticle, what: { ean: string }): ReactNode => {
    const [before, after] = t("stock.lookup.otherVendor", {
      ean: what.ean,
      name: NAME_MARK,
      vendor: article.vendor.name,
    }).split(NAME_MARK);
    return (
      <>
        {before}
        <a href={`/artikel/${article.id}`} target="_blank" rel="noopener noreferrer">
          {article.name}
        </a>
        {after}
      </>
    );
  };

  return (
    <div className={styles.field}>
      <label htmlFor={inputId} className={styles.label}>
        {t("stock.lookup.label")}
      </label>
      <div className={styles.row}>
        <input
          ref={inputRef}
          id={inputId}
          type="text"
          inputMode="search"
          enterKeyHint="search"
          autoComplete="off"
          className={styles.input}
          value={text}
          disabled={disabled}
          aria-describedby={disabled ? hintId : undefined}
          onChange={(event) => setText(event.target.value)}
          onKeyDown={onKeyDown}
        />
        {!disabled && (
          <CameraScanButton
            mode="once"
            onCode={onCameraCode}
            onClose={() => inputRef.current?.focus()}
          />
        )}
        <button
          type="button"
          tabIndex={0}
          className={styles.button}
          disabled={disabled || busy}
          aria-busy={busy || undefined}
          onClick={() => run()}
        >
          <SearchIcon />
          <span>{busy ? t("stock.lookup.busy") : t("stock.lookup.button")}</span>
        </button>
      </div>
      {disabledReason !== undefined && (
        <p id={hintId} className={styles.hint}>
          {disabledReason}
        </p>
      )}
      {message?.tone === "status" && (
        <p role="status" className={styles.status}>
          {message.text}
        </p>
      )}
      {message?.tone === "alert" && (
        <p role="alert" className={styles.error}>
          {message.text}
        </p>
      )}
      <LookupPreviewDialog
        open={preview !== null}
        input={preview?.input ?? ""}
        matches={preview?.matches ?? []}
        matchCount={preview?.matchCount ?? 0}
        stockOf={stockOf}
        onSelect={(article) => {
          setPreview(null);
          choose(article);
        }}
        onCreate={
          onCreate
            ? (prefill) => {
                setPreview(null);
                onCreate(prefill);
              }
            : undefined
        }
        onCancel={() => setPreview(null)}
      />
      <ConfirmDialog
        open={inactive !== null}
        title={t("stock.inactivePrompt.title")}
        body={t("stock.inactivePrompt.body", { name: inactive?.name ?? "" })}
        confirmLabel={t("stock.inactivePrompt.confirm")}
        tone="accent"
        onCancel={() => setInactive(null)}
        onConfirm={reactivate}
      />
      <CreateArticlePrompt
        open={missing !== null}
        kind={missing?.ean ? "ean" : "text"}
        input={missing?.input ?? ""}
        vendorName={vendorName}
        onCreate={(prefill) => {
          setMissing(null);
          onCreate?.(prefill);
        }}
        onSearch={() => {
          const input = missing?.input ?? "";
          setMissing(null);
          void search(input, "text");
        }}
        onCancel={() => setMissing(null)}
      />
    </div>
  );
}
