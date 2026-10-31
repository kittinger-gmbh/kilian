import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { SearchIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { normalise } from "../articles/ean";
import { CreateArticlePrompt } from "./CreateArticlePrompt";
import { LookupPreviewDialog } from "./LookupPreviewDialog";
import type { ArticleLookupResult, LookupArticle } from "./types";
import styles from "./ArticleLookupField.module.css";

/** Placeholder for the article name inside the "other vendor" text; split out so the name can be a link. */
const NAME_MARK = "\u0001";

export interface ArticleLookupFieldProps {
  /** One lookup per Enter; the editor sends its vendor (delivery) or location (transfer, correction). */
  onLookup: (input: string) => Promise<ArticleLookupResult>;
  /** The article to add: an EAN hit, or the one chosen in the preview. The field is cleared. */
  onAdd: (article: LookupArticle) => void;
  /** Deliveries only: offers a new article for a miss. The prefill is the EAN or the name that was searched. */
  onCreate?: (prefill: { ean?: string; name?: string }) => void;
  /** The vendor's name for the create prompt. */
  vendorName?: string;
  /** Which stock the preview shows: the total, or the stock at the chosen location. */
  stockOf: "total" | "location";
  /** While set, the field is disabled and this text says why. */
  disabledReason?: string;
  /** Moves the focus here on mount (once the header is complete). */
  autoFocus?: boolean;
}

type Missing = { ean?: string; name?: string; input: string } | null;
type Preview = { input: string; matches: LookupArticle[]; matchCount: number } | null;

/**
 * The article lookup of the movement editors (research R10, ui-routes "Movement editor" item 3). Enter starts the lookup and
 * nothing else; the result decides: an EAN hit is added, text hits open the preview, a miss offers the create prompt (delivery)
 * or says so inline. An EAN of another vendor's article is an inline error with a link.
 */
export function ArticleLookupField({
  onLookup,
  onAdd,
  onCreate,
  vendorName = "",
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
  const disabled = disabledReason !== undefined;

  useEffect(() => {
    if (autoFocus) inputRef.current?.focus();
  }, [autoFocus]);

  const notFound = (input: string, ean?: string) => {
    if (onCreate) {
      setMissing({ input, ...(ean ? { ean } : { name: input }) });
    } else {
      setMessage({ tone: "status", text: t("stock.lookup.none") });
    }
  };

  const run = async () => {
    const input = text.trim();
    if (input === "" || disabled || busy) return;
    setBusy(true);
    setMessage(null);
    let result: ArticleLookupResult;
    try {
      result = await onLookup(input);
    } catch {
      setBusy(false);
      setMessage({ tone: "alert", text: t("stock.lookup.failed") });
      return;
    }
    setBusy(false);

    if (result.kind === "ean") {
      const ean = normalise(input);
      if (result.match) {
        onAdd(result.match);
        setText("");
      } else if (result.otherVendor) {
        setMessage({ tone: "alert", text: otherVendorText(result.otherVendor, ean) });
      } else {
        notFound(input, ean);
      }
      return;
    }

    if (result.matches && result.matches.length > 0) {
      setPreview({
        input,
        matches: result.matches,
        matchCount: Number(result.matchCount ?? result.matches.length),
      });
    } else {
      notFound(input);
    }
  };

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter") {
      // Enter only looks up: the field is never part of a form submit.
      event.preventDefault();
      void run();
    }
  };

  const otherVendorText = (article: LookupArticle, ean: string): ReactNode => {
    const [before, after] = t("stock.lookup.otherVendor", {
      ean,
      name: NAME_MARK,
      vendor: article.vendor.name,
    }).split(NAME_MARK);
    return (
      <>
        {before}
        <a
          href={`/artikelverwaltung/artikel/${article.id}`}
          target="_blank"
          rel="noopener noreferrer"
        >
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
        <button
          type="button"
          className={styles.button}
          disabled={disabled || busy}
          aria-busy={busy || undefined}
          onClick={() => void run()}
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
          setText("");
          onAdd(article);
        }}
        onCreate={
          onCreate
            ? () => {
                const input = preview?.input ?? "";
                setPreview(null);
                onCreate({ name: input });
              }
            : undefined
        }
        onCancel={() => setPreview(null)}
      />
      <CreateArticlePrompt
        open={missing !== null}
        input={missing?.input ?? ""}
        vendorName={vendorName}
        onCreate={() => {
          const prefill = missing;
          setMissing(null);
          if (prefill && onCreate)
            onCreate(prefill.ean ? { ean: prefill.ean } : { name: prefill.input });
        }}
        onCancel={() => setMissing(null)}
      />
    </div>
  );
}
