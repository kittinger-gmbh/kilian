import { useEffect, useId, useMemo, useState } from "react";
import { SessionExpiredError } from "../../../../api/client";
import type { StatusMessage } from "../../../../components/StatusBar";
import { ViewState } from "../../../../components/ViewState";
import { t, type MessageKey } from "../../../../i18n/de";
import { Pagination } from "../../../../components/Pagination";
import { receiptStatusMessage } from "../../../pos/ReceiptOutcome";
import { ReceiptPrintButton } from "../../../pos/ReceiptPrintButton";
import { useReceiptPrint } from "../../../pos/useReceiptPrint";
import { stampTime } from "./fiscalTexts";
import {
  useRegisterFiscal,
  type SpecialReceiptPage,
  type SpecialReceiptRow,
} from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/** Rows per page (contract: pages of 50). */
const PAGE_SIZE = 50;

const KIND_KEY: Record<SpecialReceiptRow["kind"], MessageKey> = {
  start: "receipts.kind.start",
  null: "receipts.kind.null",
  monthly: "receipts.kind.month",
  yearly: "receipts.kind.year",
  stop: "receipts.kind.stop",
};

const pad = (n: number) => String(n).padStart(2, "0");
const isoDay = (date: Date) =>
  `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;

/** The current calendar month: the default period of the table. */
export function currentMonth(today: Date): { from: string; to: string } {
  return {
    from: isoDay(new Date(today.getFullYear(), today.getMonth(), 1)),
    to: isoDay(new Date(today.getFullYear(), today.getMonth() + 1, 0)),
  };
}

function signatureText(fiscal: SpecialReceiptRow["fiscal"]): string {
  switch (fiscal.status) {
    case "signed":
      return t("receipts.signature.signed");
    case "signedLate":
      return t("receipts.signature.late", {
        time: fiscal.signedAt ? stampTime(fiscal.signedAt) : "",
      });
    case "deviceFailed":
      return t("receipts.signature.outage");
    default:
      return t("receipts.signature.pending");
  }
}

function printText(print: SpecialReceiptRow["print"]): string {
  switch (print.status) {
    case "printed":
      return t("receipts.print.status.printed");
    case "unknown":
      return t("receipts.print.status.unclear");
    default:
      return t("receipts.print.status.notPrinted");
  }
}

type View =
  { status: "loading" } | { status: "error" } | { status: "ready"; page: SpecialReceiptPage };

/**
 * Section "Sonderbelege" of the Fiskalisierung tab (spec FR-004, ui-routes.md "Admin: Kassa › Fiskalisierung"): the register's
 * start, null, monthly, yearly and stop receipts with Nr., Zeit, Art, Belegnummer, Signatur and Druck, filtered by "Von" and
 * "Bis" (default: the current month), 50 per page, and the print icon button of the review rows. The print's outcome goes to
 * the tab's status bar (`onMessage`).
 */
export function SpecialReceiptsTable({
  registerId,
  printerName,
  onMessage,
}: {
  registerId: string;
  /** The register's Bondrucker, named in the print error texts. */
  printerName: string | null;
  onMessage: (message: StatusMessage) => void;
}) {
  const { listSpecialReceipts } = useRegisterFiscal();
  const [period, setPeriod] = useState(() => currentMonth(new Date()));
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const [view, setView] = useState<View>({ status: "loading" });
  const headingId = useId();
  const fromId = useId();
  const toId = useId();
  const receipt = useReceiptPrint(registerId, printerName, () => setAttempt((n) => n + 1));
  const { reprint } = receipt;
  const node = useMemo(
    () => receiptStatusMessage(receipt.state, (transactionId) => void reprint(transactionId)),
    [receipt.state, reprint],
  );
  useEffect(() => {
    if (node) onMessage(node);
  }, [node, onMessage]);

  const { from, to } = period;
  useEffect(() => {
    if (from === "" || to === "") return;
    const controller = new AbortController();
    listSpecialReceipts(registerId, { from, to, page }, controller.signal).then(
      (answer) => {
        if (!controller.signal.aborted) setView({ status: "ready", page: answer });
      },
      (error: unknown) => {
        if (controller.signal.aborted || error instanceof SessionExpiredError) return;
        setView({ status: "error" });
      },
    );
    return () => controller.abort();
  }, [listSpecialReceipts, registerId, from, to, page, attempt]);

  const change = (next: Partial<typeof period>) => {
    setPeriod((current) => ({ ...current, ...next }));
    setPage(1);
  };

  const items = view.status === "ready" ? view.page.items : [];
  const total = view.status === "ready" ? Number(view.page.total) : 0;

  return (
    <section className={styles.group} aria-labelledby={headingId}>
      <h2 id={headingId}>{t("fiscal.special.title")}</h2>
      <div className={styles.exportForm}>
        <div className={styles.field}>
          <label htmlFor={fromId}>{t("fiscal.dep.from")}</label>
          <input
            id={fromId}
            type="date"
            value={from}
            onChange={(event) => change({ from: event.target.value })}
          />
        </div>
        <div className={styles.field}>
          <label htmlFor={toId}>{t("fiscal.dep.to")}</label>
          <input
            id={toId}
            type="date"
            value={to}
            onChange={(event) => change({ to: event.target.value })}
          />
        </div>
      </div>

      {view.status === "loading" && <ViewState kind="loading" />}
      {view.status === "error" && (
        <ViewState
          kind="error"
          text={t("fiscal.special.failed")}
          onRetry={() => {
            setView({ status: "loading" });
            setAttempt((n) => n + 1);
          }}
        />
      )}
      {view.status === "ready" && items.length === 0 && (
        <p className={styles.hint}>{t("fiscal.special.empty")}</p>
      )}
      {view.status === "ready" && items.length > 0 && (
        <>
          <div className={styles.tableWrap}>
            <table className={styles.table} aria-labelledby={headingId}>
              <thead>
                <tr>
                  <th scope="col">{t("fiscal.special.col.number")}</th>
                  <th scope="col">{t("fiscal.special.col.time")}</th>
                  <th scope="col">{t("fiscal.special.col.kind")}</th>
                  <th scope="col">{t("receipts.number.label")}</th>
                  <th scope="col">{t("receipts.signature.label")}</th>
                  <th scope="col">{t("receipts.print.label")}</th>
                  <th scope="col">
                    <span className="visually-hidden">{t("common.column.actions")}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {items.map((item) => (
                  <tr key={item.transactionId}>
                    <td>{String(item.number)}</td>
                    <td>{stampTime(item.recordedAt)}</td>
                    <td>{t(KIND_KEY[item.kind])}</td>
                    <td>{item.fiscal.receiptNumber ?? "–"}</td>
                    <td>{signatureText(item.fiscal)}</td>
                    <td>{printText(item.print)}</td>
                    <td className={styles.rowTools}>
                      <ReceiptPrintButton
                        number={item.number}
                        print={item.print}
                        onPrint={() => void reprint(item.transactionId)}
                      />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            page={page}
            pageCount={Math.max(1, Math.ceil(total / PAGE_SIZE))}
            onPageChange={setPage}
          />
        </>
      )}
    </section>
  );
}
