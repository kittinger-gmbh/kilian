import { useId, useState } from "react";
import { t } from "../../../../i18n/de";
import { NullReceiptDialog } from "../../../pos/NullReceiptDialog";
import type { SpecialReceiptResult } from "../../../pos/useCashApi";
import { formatTime, formatDate } from "../../../../components/formatStamp";
import type { StatusMessage } from "../../../../components/StatusBar";
import { stampTime } from "./fiscalTexts";
import { useRegisterFiscal, type FiscalOutage, type RegisterFiscal } from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

const OUTAGE_KIND_KEY = {
  deviceFailed: "fiscal.outages.kind.deviceFailed",
  middlewareUnreachable: "fiscal.outages.kind.unreachable",
} as const;

/**
 * Section "Betrieb" of the Fiskalisierung tab (ui-routes.md "Admin: Kassa › Fiskalisierung"): "Nullbeleg erstellen" (with
 * "Nullbeleg erstellen (Ausfall beenden)" while a device failure is open) and the table "Ausfälle" with its
 * "Als gemeldet markieren". The Jahresbelege, Sonderbelege, DEP-Export and retirement come with their stories.
 */
export function FiscalOperation({
  registerId,
  fiscal,
  onChanged,
  onMessage,
  onRecorded,
}: {
  registerId: string;
  fiscal: RegisterFiscal;
  /** Reload the tab after a write. */
  onChanged: () => void;
  onMessage: (message: StatusMessage) => void;
  /** The null receipt was recorded; the tab follows its print. */
  onRecorded: (result: SpecialReceiptResult) => void;
}) {
  const { markOutageReported } = useRegisterFiscal();
  const [nullOpen, setNullOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const headingId = useId();
  const outagesId = useId();

  const openDeviceFailure = fiscal.outages.some(
    (outage) => outage.kind === "deviceFailed" && !outage.endedAt,
  );

  const markReported = async (outage: FiscalOutage) => {
    setBusy(true);
    try {
      const result = await markOutageReported(registerId, outage.id);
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
      <h2 id={headingId}>{t("fiscal.operation.title")}</h2>
      <button
        type="button"
        tabIndex={0}
        className={styles.secondary}
        onClick={() => setNullOpen(true)}
      >
        {openDeviceFailure
          ? t("fiscal.outages.endWithNullReceipt")
          : t("fiscal.operation.nullReceipt")}
      </button>

      {fiscal.outages.length > 0 && (
        <>
          <h3 id={outagesId}>{t("fiscal.outages.title")}</h3>
          <div className={styles.tableWrap}>
            <table className={styles.table} aria-labelledby={outagesId}>
              <thead>
                <tr>
                  <th scope="col">{t("fiscal.outages.col.start")}</th>
                  <th scope="col">{t("fiscal.outages.col.end")}</th>
                  <th scope="col">{t("fiscal.outages.col.kind")}</th>
                  <th scope="col">{t("fiscal.outages.col.receipts")}</th>
                  <th scope="col">{t("fiscal.outages.col.reported")}</th>
                </tr>
              </thead>
              <tbody>
                {fiscal.outages.map((outage) => (
                  <tr key={outage.id}>
                    <td>{stampTime(outage.startedAt)}</td>
                    <td>{outage.endedAt ? stampTime(outage.endedAt) : "–"}</td>
                    <td>{t(OUTAGE_KIND_KEY[outage.kind])}</td>
                    <td>{String(outage.affectedCount)}</td>
                    <td>
                      {outage.reported ? (
                        `${formatDate(outage.reported.at)} ${formatTime(outage.reported.at)}${outage.reported.by ? ` ${outage.reported.by}` : ""}`
                      ) : (
                        <button
                          type="button"
                          tabIndex={0}
                          className={styles.secondary}
                          disabled={busy}
                          onClick={() => void markReported(outage)}
                        >
                          {t("fiscal.outage.markReported")}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}

      <NullReceiptDialog
        open={nullOpen}
        registerId={registerId}
        onClose={() => setNullOpen(false)}
        onSaved={(result) => {
          setNullOpen(false);
          onRecorded(result);
        }}
      />
    </section>
  );
}
