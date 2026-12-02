import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import type { CardPayment, CardPaymentStatus, CardTerminalStatus } from "./types";

// The German texts of the card payment step (specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step").

/** The key under which an ended payment is remembered as seen on this device (resume shows it once). */
const seenKey = (paymentId: string) => `kilian.pos.cardSeen.${paymentId}`;

export function wasCardPaymentSeen(paymentId: string): boolean {
  try {
    return sessionStorage.getItem(seenKey(paymentId)) !== null;
  } catch {
    return false;
  }
}

export function markCardPaymentSeen(paymentId: string): void {
  try {
    sessionStorage.setItem(seenKey(paymentId), "1");
  } catch {
    // Without storage the outcome may be shown once more after a reload.
  }
}

/** The key under which a payment is remembered as followed in this browser tab (it was active here). */
const followedKey = (paymentId: string) => `kilian.pos.cardFollowed.${paymentId}`;

/** This tab started or followed the payment while it was active; only then is its end shown on resume. */
export function wasCardPaymentFollowed(paymentId: string): boolean {
  try {
    return sessionStorage.getItem(followedKey(paymentId)) !== null;
  } catch {
    return false;
  }
}

export function markCardPaymentFollowed(paymentId: string): void {
  try {
    sessionStorage.setItem(followedKey(paymentId), "1");
  } catch {
    // Without storage an ended payment is not shown after a reload.
  }
}

/** The terminal can take a payment: `online`, or `busy` (a busy shared terminal stays choosable, the start may be refused). */
export function isCardUsable(status: CardTerminalStatus): boolean {
  return status === "online" || status === "busy";
}

/** Why "Karte" is not plain available: text for the line below the method control; `blocking` when "Karte" is disabled. */
export function terminalReason(
  status: CardTerminalStatus,
): { text: string; blocking: boolean } | null {
  switch (status) {
    case "online":
      return null;
    case "busy":
      return { text: t("pos.card.reason.busy"), blocking: false };
    case "offline":
      return { text: t("pos.card.reason.offline"), blocking: true };
    case "lockInactive":
      return { text: t("pos.card.reason.lockInactive"), blocking: true };
    case "inactive":
      return { text: t("pos.card.reason.inactive"), blocking: true };
    case "busyUnclear":
      return { text: t("pos.card.reason.busyUnclear"), blocking: true };
  }
}

/** The text of a refused start (409 `code`), or null when the code is no card refusal (the 010 dialogs handle those). */
export function cardRefusalText(code: string | undefined): string | null {
  switch (code) {
    case "terminalOffline":
      return t("pos.card.refusal.terminalOffline");
    case "terminalBusy":
      return t("pos.card.refusal.terminalBusy");
    case "serviceUnavailable":
      return t("pos.card.refusal.serviceUnavailable");
    case "configuration":
    case "noCardTerminal":
      return t("pos.card.refusal.configuration");
    case "terminalInactive":
      return t("pos.card.reason.inactive");
    case "menuLockInactive":
      return t("pos.card.reason.lockInactive");
    case "menuLockUnavailable":
      return t("pos.card.refusal.menuLockUnavailable");
    case "abortNotPossible":
      return t("pos.card.refusal.abortNotPossible");
    default:
      return null;
  }
}

/** The progress line of the panel for an active payment (`starting` is the request that has not been answered yet). */
export function cardProgressText(
  status: "starting" | CardPaymentStatus,
  progress: CardPayment["progress"],
): string {
  if (status === "starting") return t("pos.card.progress.starting");
  if (status === "timingOut") return t("pos.card.progress.timingOut");
  switch (progress) {
    case "waitingForCard":
      return t("pos.card.progress.waitingForCard");
    case "waitingForPin":
      return t("pos.card.progress.waitingForPin");
    case "waitingForSignature":
      return t("pos.card.progress.waitingForSignature");
    default:
      return t("pos.card.progress.processing");
  }
}

export interface CardOutcome {
  /** `error` is an alert, `info` a status. */
  tone: "error" | "info";
  text: string;
}

/** The banner of an ended payment that took no money; null for an active or a succeeded payment. */
export function cardOutcome(payment: CardPayment): CardOutcome | null {
  switch (payment.status) {
    case "failed": {
      const refusal = payment.failureCode ? cardRefusalText(payment.failureCode) : null;
      return { tone: "error", text: refusal ?? t("pos.card.outcome.failed") };
    }
    case "aborted":
      return { tone: "info", text: t("pos.card.outcome.aborted") };
    case "timedOut":
      return { tone: "error", text: t("pos.card.outcome.timedOut") };
    case "resolvedFailed":
      return { tone: "info", text: t("pos.card.outcome.resolvedFailed") };
    default:
      return null;
  }
}

/** The recorded sale of a settled payment, when the answer carries it (`sale` is the stored request until then). */
export function settledSale(payment: CardPayment): { number: number } | null {
  const sale = payment.sale;
  return sale && "number" in sale ? { number: Number(sale.number) } : null;
}

/** "Verkauf 7 über 9,90 € abgeschlossen (Karte)." for the status bar. */
export function cardSoldMessage(payment: CardPayment): string {
  const sale = settledSale(payment);
  return t(Number(payment.cashPart) > 0 ? "pos.pay.success.cashAndCard" : "pos.pay.success.card", {
    number: sale?.number ?? "",
    amount: formatEuro(Number(payment.total)),
  });
}
