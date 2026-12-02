import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { t } from "../../i18n/de";
import { ArticleSearchForm, useSearchReferences } from "./ArticleSearchForm";
import { ArticleSearchResults } from "./ArticleSearchResults";
import type { Article } from "./types";
import {
  parseSearch,
  toSearchParams,
  useArticleSearch,
  useMemorySearchStore,
} from "./useArticleSearch";
import styles from "./ArticleSearchDialog.module.css";

export interface ArticleSearchDialogProps {
  /**
   * Prefilled drafts (for example the text of a lookup); the search runs only after "Suchen". `q` is the text of
   * the point of sale's scan field: it prefills the name and searches at once.
   */
  initial?: { name?: string; ean?: string; q?: string };
  /** "Auswählen" of a row, or Enter on a focused row. */
  onPick: (article: Article) => void;
  /** "Abbrechen" and Escape. */
  onClose: () => void;
  /** Deactivated rows show "Deaktiviert" and no enabled "Auswählen" (point of sale). */
  pickActiveOnly?: boolean;
  /**
   * The point of sale's dialog: a wider dialog with the criteria in fewer rows, no purchase price filters and
   * no purchase price or status column in the result.
   */
  compact?: boolean;
}

const FOCUSABLE =
  "a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])";

/**
 * The query the dialog starts from: the prefilled drafts. A scanned text (`q`) is searched as the name at once;
 * other drafts wait for "Suchen".
 */
function initialQuery(initial: ArticleSearchDialogProps["initial"]): URLSearchParams {
  const query = initial?.q?.trim();
  const params = toSearchParams({
    ...parseSearch(new URLSearchParams()),
    name: initial?.name ?? (query ? query : undefined),
    ean: initial?.ean,
  });
  if (query) {
    params.set("run", "1");
  }
  return params;
}

/** The criteria, the result and "Auswählen" per row; its state is in memory, the page's address is not touched. */
function ArticleSearchBody({
  initial,
  onPick,
  pickActiveOnly,
  compact,
}: {
  initial: ArticleSearchDialogProps["initial"];
  onPick: (article: Article) => void;
  pickActiveOnly: boolean;
  compact: boolean;
}) {
  const store = useMemorySearchStore(initialQuery(initial));
  const search = useArticleSearch(store, { compact });
  const references = useSearchReferences();
  const idPrefix = useId();
  return (
    <>
      <ArticleSearchForm
        search={search}
        references={references}
        idPrefix={idPrefix}
        compact={compact}
      />
      <ArticleSearchResults
        search={search}
        locations={references.locations}
        pick={{ label: t("articles.search.dialog.pick"), onPick, activeOnly: pickActiveOnly }}
        compact={compact}
      />
    </>
  );
}

/**
 * The advanced article search in a wide native dialog ("Artikel suchen"). Mounted only while it is open: it
 * opens on mount, takes the focus on the name field and returns the focus to the element that opened it.
 */
export function ArticleSearchDialog({
  initial,
  onPick,
  onClose,
  pickActiveOnly = false,
  compact = false,
}: ArticleSearchDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  // Captured while rendering: the effects below move the focus, the opener must be the element before.
  const [opener] = useState<HTMLElement | null>(() =>
    document.activeElement instanceof HTMLElement ? document.activeElement : null,
  );

  useEffect(() => {
    const dialog = dialogRef.current;
    dialog?.showModal();
    dialog?.querySelector<HTMLInputElement>("input")?.focus();
    return () => {
      dialog?.close();
      opener?.focus();
    };
  }, [opener]);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      onClose();
      return;
    }
    if (event.key !== "Tab") {
      return;
    }
    // Tab wraps inside the dialog, as the other dialogs do.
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
      className={compact ? `${styles.dialog} ${styles.compact}` : styles.dialog}
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
    >
      <h2 id={titleId} className={styles.title}>
        {t("articles.search.dialog.title")}
      </h2>
      <ArticleSearchBody
        initial={initial}
        onPick={onPick}
        pickActiveOnly={pickActiveOnly}
        compact={compact}
      />
      <div className={styles.actions}>
        <button type="button" tabIndex={0} onClick={onClose}>
          {t("common.cancel")}
        </button>
      </div>
    </dialog>
  );
}
