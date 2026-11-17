import { useEffect, useId, useRef } from "react";
import { t } from "../../i18n/de";
import styles from "./CreateArticlePrompt.module.css";

/** What the article form is preset with: the EAN, or the name or the manufacturer number that was searched. */
export type ArticlePrefill = { ean: string } | { name: string } | { manufacturerNumber: string };

/** Longest input shown in full in a create button; a longer one is cut with "…" (the dialog text shows it whole). */
const BUTTON_INPUT_LENGTH = 40;

/** The input as it is shown in a create button's label. */
export function shortenForButton(input: string): string {
  return input.length > BUTTON_INPUT_LENGTH ? `${input.slice(0, BUTTON_INPUT_LENGTH)}…` : input;
}

export interface CreateArticlePromptProps {
  open: boolean;
  /** `ean`: a valid EAN without article (the search and the create button); `text`: a name or number without hit (two create buttons). */
  kind: "ean" | "text";
  /** What was typed or scanned. */
  input: string;
  vendorName: string;
  /** Opens the article form preset with the input; the editor navigates. */
  onCreate: (prefill: ArticlePrefill) => void;
  /** `ean` only: runs the text search with the same input (`mode=text`). */
  onSearch?: () => void;
  /** Keeps the input in the editor. */
  onCancel: () => void;
}

interface Action {
  label: string;
  className?: string;
  onClick: () => void;
}

/**
 * Offered by a delivery when no article matches (ui-routes, "Dialogs"): the EAN dialog for a valid EAN without article, or the
 * create prompt for a text without a hit. A native dialog with its own buttons, as the lookup preview is.
 */
export function CreateArticlePrompt({
  open,
  kind,
  input,
  vendorName,
  onCreate,
  onSearch,
  onCancel,
}: CreateArticlePromptProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const firstRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const bodyId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.hasAttribute("open")) {
      dialog.showModal();
      firstRef.current?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
    }
  }, [open]);

  const actions: Action[] =
    kind === "ean"
      ? [
          { label: t("stock.eanMiss.search"), onClick: () => onSearch?.() },
          {
            label: t("stock.eanMiss.create"),
            className: styles.accent,
            onClick: () => onCreate({ ean: input }),
          },
        ]
      : [
          {
            label: t("stock.create.byName", { input: shortenForButton(input) }),
            className: styles.accent,
            onClick: () => onCreate({ name: input }),
          },
          {
            label: t("stock.create.byManufacturerNumber", { input: shortenForButton(input) }),
            className: styles.accent,
            onClick: () => onCreate({ manufacturerNumber: input }),
          },
        ];

  return (
    <dialog
      ref={dialogRef}
      role="alertdialog"
      className={styles.dialog}
      aria-labelledby={titleId}
      aria-describedby={bodyId}
      onCancel={(event) => {
        event.preventDefault();
        onCancel();
      }}
    >
      {open && (
        <>
          <h2 id={titleId} className={styles.title}>
            {t("stock.create.title")}
          </h2>
          <p id={bodyId} className={styles.body}>
            {kind === "ean"
              ? t("stock.eanMiss.body", { ean: input, vendor: vendorName })
              : t("stock.create.body", { input, vendor: vendorName })}
          </p>
          <div className={styles.actions}>
            {actions.map((action, index) => (
              <button
                key={action.label}
                ref={index === 0 ? firstRef : undefined}
                type="button"
                tabIndex={0}
                className={action.className}
                onClick={action.onClick}
              >
                {action.label}
              </button>
            ))}
            <button type="button" tabIndex={0} className={styles.cancel} onClick={onCancel}>
              {t("common.cancel")}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
