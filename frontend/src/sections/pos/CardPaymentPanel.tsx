import { useEffect, useRef } from "react";

import { AlertTriangleIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { cardProgressText } from "./cardMessages";
import type { CardPayment, CardPaymentStatus } from "./types";
import styles from "./CardPaymentPanel.module.css";

const euros = (cents: number) => formatEuro(cents / 100);

export interface CardPaymentPanelProps {
  /** `starting` is also the state before the server has answered the start request. */
  status: "starting" | CardPaymentStatus;
  progress?: CardPayment["progress"];
  amountCents: number;
  terminalName: string;
  /** The cash part and its change of a split payment (US4). */
  cashPartCents?: number;
  changeCents?: number | null;
  /** Hook point of US2: the abort button is shown in `starting` and `running` when a handler is given. */
  onAbort?: () => void;
  /** The abort was requested: the button shows "Abbruch wird angefordert …" and is disabled. */
  abortRequested?: boolean;
  /** Admin hook point of US2: the "Als fehlgeschlagen markieren" button is shown for an unclear payment when a handler is given. */
  onResolve?: () => void;
}

/**
 * The card payment panel (ui-routes.md "Card payment panel", design-guidelines 3r): amount, terminal, the progress in a polite
 * live region and, for an unclear result, the warning block. The page around it is locked by the caller.
 */
export function CardPaymentPanel({
  status,
  progress = null,
  amountCents,
  terminalName,
  cashPartCents = 0,
  changeCents = null,
  onAbort,
  abortRequested = false,
  onResolve,
}: CardPaymentPanelProps) {
  const unclear = status === "unclear";
  const canAbort = onAbort !== undefined && (status === "starting" || status === "running");
  const canResolve = unclear && onResolve !== undefined;
  // The panel replaces the start button: it takes the focus when it opens, so keyboard and screen reader users stay in the
  // payment instead of landing on the page body (design-guidelines 3r, ui-routes.md "Focus").
  const panelRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    panelRef.current?.focus();
  }, []);
  return (
    <div
      ref={panelRef}
      className={styles.panel}
      role="group"
      aria-label={t("pos.card.panel")}
      tabIndex={-1}
    >
      <p className={styles.amount}>{euros(amountCents)}</p>
      <p className={styles.detail}>{t("pos.card.terminal", { name: terminalName })}</p>
      {cashPartCents > 0 && (
        <p className={styles.detail}>
          {changeCents !== null && changeCents > 0
            ? t("pos.card.cashPart", { cash: euros(cashPartCents), change: euros(changeCents) })
            : t("pos.card.cashPart.noChange", { cash: euros(cashPartCents) })}
        </p>
      )}
      <div className={styles.progressRow}>
        {!unclear && (
          <span className={styles.spinner} data-testid="card-spinner" aria-hidden="true" />
        )}
        <div
          className={unclear ? `${styles.progress} ${styles.warning}` : styles.progress}
          aria-live="polite"
        >
          {unclear ? (
            <>
              <p className={styles.warningText}>
                <AlertTriangleIcon size={24} /> {t("pos.card.unclear")}
              </p>
              <p className={styles.note}>{t("pos.card.unclear.polling")}</p>
            </>
          ) : (
            <p className={styles.text}>{cardProgressText(status, progress)}</p>
          )}
        </div>
      </div>
      {canAbort && (
        <button
          type="button"
          tabIndex={0}
          className={styles.abort}
          data-touch="primary"
          disabled={abortRequested}
          onClick={onAbort}
        >
          {abortRequested ? t("pos.card.aborting") : t("pos.card.abort")}
        </button>
      )}
      {canResolve && (
        <button
          type="button"
          tabIndex={0}
          className={styles.resolve}
          data-touch="primary"
          onClick={onResolve}
        >
          {t("pos.card.resolve")}
        </button>
      )}
    </div>
  );
}
