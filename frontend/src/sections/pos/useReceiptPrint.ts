import { useCallback, useEffect, useRef, useState } from "react";
import { ConflictError, SessionExpiredError } from "../../api/client";
import { t } from "../../i18n/de";
import { printerStatusShortText } from "../printers/printerTexts";
import { newId } from "./newId";
import type { ReceiptPrintResult } from "./types";
import { usePosApi } from "./usePosApi";

/** The browser follows a print every 500 ms (research R23); the server settles an automatic print within about 30 s. */
export const RECEIPT_POLL_MS = 500;
/** After this long without a final outcome the print counts as unclear. */
export const RECEIPT_FOLLOW_MS = 25_000;

/** What the status bar shows about a receipt print. */
export type ReceiptPrintState =
  | { phase: "printing"; lead: string | null; muted?: boolean }
  | {
      phase: "done";
      tone: "success" | "warning" | "error";
      text: string;
      /** The print can be started again with "Beleg drucken". */
      retry: boolean;
      transactionId: string;
    };

/** The outcome of a finished print as text; `printerName` is the register's Bondrucker (named by `printerUnavailable`). */
export function receiptOutcome(
  result: ReceiptPrintResult,
  printerName: string | null,
): { tone: "success" | "warning" | "error"; text: string; retry: boolean } {
  switch (result.outcome) {
    case "sent":
      if (result.variant === "outageOriginal") {
        return { tone: "warning", text: t("receipts.print.outage"), retry: false };
      }
      if (result.variant === "copy") {
        return { tone: "success", text: t("receipts.print.copyPrinted"), retry: false };
      }
      return {
        tone: "success",
        text: t("receipts.print.printed", { number: result.fiscal.receiptNumber ?? "" }),
        retry: false,
      };
    case "unknown":
      return { tone: "error", text: t("receipts.print.unknown"), retry: true };
    default:
      break;
  }
  switch (result.reason) {
    case "printerUnavailable":
      return {
        tone: "error",
        text: t("receipts.print.printerUnavailable", {
          name: printerName ?? "",
          status: result.printerStatus
            ? printerStatusShortText(result.printerStatus, "receipt")
            : "",
        }),
        retry: true,
      };
    case "paperOut":
      return { tone: "error", text: t("receipts.print.paperOut"), retry: true };
    case "expired":
      return { tone: "error", text: t("receipts.print.expired"), retry: true };
    case "notReached":
      return { tone: "error", text: t("receipts.print.unknown"), retry: true };
    default:
      // printerOffline, printerPaused, printerError
      return { tone: "error", text: t("receipts.print.printerOffline"), retry: true };
  }
}

const isFinal = (result: ReceiptPrintResult) =>
  result.outcome !== "queued" && result.outcome !== "pending";

export interface ReceiptPrintController {
  /** Null while nothing is followed. */
  state: ReceiptPrintState | null;
  /**
   * Follows a print the server started (the automatic one after a sale); `lead` is the sale's text shown before "Beleg wird
   * gedruckt …". `successText` replaces "Beleg {Nummer} gedruckt." when the print is sent (a null receipt: "Nullbeleg {Nummer} gedruckt.").
   */
  follow(target: {
    transactionId: string;
    printId: string;
    lead?: string;
    successText?: string;
  }): void;
  /** "Beleg drucken": starts a print with a new id and follows it. */
  reprint(transactionId: string): Promise<void>;
  /** A receipt that is not printed automatically (a card sale confirmed late, FR-038): shows `text` with the action "Beleg drucken". */
  offer(transactionId: string, text: string, tone?: "success" | "warning"): void;
  /** The person dismissed the message: a print that is still running goes on and reports its outcome later; anything else is cleared. */
  dismiss(): void;
  clear(): void;
}

/**
 * Follows receipt prints for the status bar (ui-routes.md "After „Verkauf abschließen“"): polls `getReceiptPrint` every 500 ms
 * up to 25 s and turns the outcome into a text. No print is started on its own: the server starts the automatic one, and
 * `reprint` is the person's "Beleg drucken". `onSettled` is called when a print ended (the caller refreshes its counts).
 */
export function useReceiptPrint(
  registerId: string,
  printerName: string | null,
  onSettled?: () => void,
): ReceiptPrintController {
  const api = usePosApi();
  const [state, setState] = useState<ReceiptPrintState | null>(null);
  const [target, setTarget] = useState<{
    transactionId: string;
    printId: string;
    successText?: string;
  } | null>(null);
  const settled = useRef(onSettled);
  const name = useRef(printerName);
  useEffect(() => {
    settled.current = onSettled;
    name.current = printerName;
  });

  const finish = useCallback(
    (transactionId: string, result: ReceiptPrintResult, successText?: string) => {
      setTarget(null);
      const outcome = receiptOutcome(result, name.current);
      const text = successText && result.outcome === "sent" ? successText : outcome.text;
      setState({ phase: "done", ...outcome, text, transactionId });
      settled.current?.();
    },
    [],
  );

  const printId = target?.printId ?? null;
  const transactionId = target?.transactionId ?? null;
  const successText = target?.successText;
  useEffect(() => {
    if (printId === null || transactionId === null) return;
    let cancelled = false;
    let timer: number | undefined;
    const started = Date.now();
    const tick = async () => {
      let result: ReceiptPrintResult | null = null;
      try {
        result = await api.getReceiptPrint(registerId, printId);
      } catch (error) {
        if (error instanceof SessionExpiredError) return;
        // A failed request is tried again on the next tick.
      }
      if (cancelled) return;
      if (result !== null && isFinal(result)) {
        finish(transactionId, result, successText);
        return;
      }
      if (Date.now() - started >= RECEIPT_FOLLOW_MS) {
        setTarget(null);
        setState({
          phase: "done",
          tone: "error",
          text: t("receipts.print.unknown"),
          retry: true,
          transactionId,
        });
        settled.current?.();
        return;
      }
      timer = window.setTimeout(() => void tick(), RECEIPT_POLL_MS);
    };
    void tick();
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [api, registerId, printId, transactionId, successText, finish]);

  const follow = useCallback(
    (next: { transactionId: string; printId: string; lead?: string; successText?: string }) => {
      setState({ phase: "printing", lead: next.lead ?? null });
      setTarget({
        transactionId: next.transactionId,
        printId: next.printId,
        successText: next.successText,
      });
    },
    [],
  );

  const reprint = useCallback(
    async (id: string) => {
      setTarget(null);
      setState({ phase: "printing", lead: null });
      const newPrintId = newId();
      try {
        const result = await api.printReceipt(registerId, id, newPrintId);
        if (isFinal(result)) finish(id, result);
        else follow({ transactionId: id, printId: newPrintId });
      } catch (error) {
        if (error instanceof SessionExpiredError) return;
        const refusal =
          error instanceof ConflictError && error.code === "noReceiptPrinter"
            ? t("pos.refusal.noReceiptPrinter")
            : t("receipts.print.unknown");
        setState({ phase: "done", tone: "error", text: refusal, retry: true, transactionId: id });
      }
    },
    [api, registerId, finish, follow],
  );

  const offer = useCallback((id: string, text: string, tone: "success" | "warning" = "warning") => {
    setTarget(null);
    setState({ phase: "done", tone, text, retry: true, transactionId: id });
  }, []);

  const dismiss = useCallback(() => {
    setState((current) => (current?.phase === "printing" ? { ...current, muted: true } : null));
  }, []);

  const clear = useCallback(() => {
    setTarget(null);
    setState(null);
  }, []);

  const visible = state?.phase === "printing" && state.muted ? null : state;
  return { state: visible, follow, reprint, offer, dismiss, clear };
}
