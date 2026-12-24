import { useId, useState } from "react";
import { t } from "../../../../i18n/de";
import type { StatusMessage } from "../../../../components/StatusBar";
import { stampTime } from "./fiscalTexts";
import { useRegisterFiscal, type RegisterFiscal } from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/**
 * Section "Jahresbelege" of the Fiskalisierung tab: one row per yearly receipt with its number and check stamp. An unchecked
 * receipt offers "Als geprüft markieren" (`PUT …/fiscal/yearly-receipts/{transactionId}/checked`); the deadline (15 February)
 * is named by the warning `yearlyReceiptUnchecked`.
 */
export function FiscalYearly({
  registerId,
  fiscal,
  onChanged,
  onMessage,
}: {
  registerId: string;
  fiscal: RegisterFiscal;
  /** Reload the tab after a write. */
  onChanged: () => void;
  onMessage: (message: StatusMessage) => void;
}) {
  const headingId = useId();
  const { markYearlyReceiptChecked } = useRegisterFiscal();
  const [busy, setBusy] = useState(false);
  const rows = fiscal.yearlyReceipts ?? [];
  if (rows.length === 0) {
    return null;
  }

  const markChecked = async (transactionId: string) => {
    setBusy(true);
    try {
      const result = await markYearlyReceiptChecked(registerId, transactionId);
      if (result.kind === "saved") {
        onChanged();
      } else {
        onMessage({ tone: "error", text: t("fiscal.actionFailed") });
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className={styles.group} aria-labelledby={headingId}>
      <h2 id={headingId}>{t("fiscal.yearly.title")}</h2>
      <div className={styles.tableWrap}>
        <table className={styles.table} aria-labelledby={headingId}>
          <thead>
            <tr>
              <th scope="col">{t("fiscal.yearly.col.year")}</th>
              <th scope="col">{t("fiscal.yearly.col.number")}</th>
              <th scope="col">{t("fiscal.yearly.col.checked")}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.transactionId}>
                <td>{String(row.year)}</td>
                <td>{row.receiptNumber ?? "–"}</td>
                <td>
                  {row.checked ? (
                    `${stampTime(row.checked.at)} ${row.checked.by}`
                  ) : (
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.secondary}
                      disabled={busy}
                      onClick={() => void markChecked(row.transactionId)}
                    >
                      {t("fiscal.yearly.markChecked")}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}
