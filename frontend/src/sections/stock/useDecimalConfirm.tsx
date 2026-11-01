import { useCallback, useRef, useState, type ReactNode } from "react";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import { formatQuantity } from "./formatQuantity";

/** A count that was typed with decimals and waits for the user's confirmation (research R9). */
export interface DecimalRequest {
  /** Identifies the field, for example line and location. */
  key: string;
  articleName: string;
  value: number;
  /** "Übernehmen": the value is released. */
  accept: () => void;
  /** "Korrigieren" (and Esc): the caller focuses the field with the value selected. */
  correct: () => void;
}

export interface DecimalConfirm {
  /** Accepts at once for whole numbers and for values confirmed before; otherwise opens the dialog. */
  confirm: (request: DecimalRequest) => void;
  /** True for whole numbers, and for a decimal value the user confirmed (or the server holds). Only these go to autosave. */
  isConfirmed: (key: string, value: number) => boolean;
  /** Marks a value as confirmed, for values loaded from the server. */
  markConfirmed: (key: string, value: number) => void;
  /** Render this once in the editor. */
  dialog: ReactNode;
}

/**
 * The decimal confirmation of count fields (research R9, ui-routes "Dialogs"). Confirmed values are remembered per field and
 * value: a confirmed value is not asked again until it changes. The hook only decides; the field reports when it is left.
 */
export function useDecimalConfirm(): DecimalConfirm {
  const confirmed = useRef(new Map<string, number>());
  const [pending, setPending] = useState<DecimalRequest | null>(null);

  const isConfirmed = useCallback(
    (key: string, value: number) => Number.isInteger(value) || confirmed.current.get(key) === value,
    [],
  );

  const markConfirmed = useCallback((key: string, value: number) => {
    confirmed.current.set(key, value);
  }, []);

  const confirm = useCallback(
    (request: DecimalRequest) => {
      if (isConfirmed(request.key, request.value)) {
        request.accept();
        return;
      }
      setPending(request);
    },
    [isConfirmed],
  );

  const dialog = (
    <ConfirmDialog
      open={pending !== null}
      title={t("stock.decimal.title")}
      body={
        pending
          ? t("stock.decimal.body", {
              article: pending.articleName,
              value: formatQuantity(pending.value),
            })
          : ""
      }
      confirmLabel={t("stock.decimal.accept")}
      cancelLabel={t("stock.decimal.correct")}
      tone="accent"
      onCancel={() => {
        const request = pending;
        setPending(null);
        // Deferred: the dialog returns the focus to its opener when it closes, after this handler.
        if (request) window.setTimeout(request.correct, 0);
      }}
      onConfirm={async () => {
        const request = pending;
        if (request) {
          confirmed.current.set(request.key, request.value);
          setPending(null);
          request.accept();
        }
        return false;
      }}
    />
  );

  return { confirm, isConfirmed, markConfirmed, dialog };
}
