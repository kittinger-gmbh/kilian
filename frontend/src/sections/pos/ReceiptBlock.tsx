import { useEffect, useId, useState } from "react";
import { Collapsible } from "../../components/Collapsible";
import { PrinterIcon } from "../../components/Icons";
import { formatDate, formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import type { ReceiptPrintSummary, TransactionFiscal } from "./types";
import { usePosApi } from "./usePosApi";
import styles from "./ReceiptBlock.module.css";

/** The signature status as text ("Signiert", "Nachsigniert am {Zeit}", …). */
function signatureText(fiscal: TransactionFiscal): string {
  switch (fiscal.status) {
    case "signed":
      return t("receipts.signature.signed");
    case "signedLate":
      return t("receipts.signature.late", {
        time: fiscal.signedAt
          ? `${formatDate(fiscal.signedAt)} ${formatTime(fiscal.signedAt)}`
          : "",
      });
    case "deviceFailed":
      return t("receipts.signature.outage");
    case "pending":
      return t("receipts.signature.pending");
  }
}

function printStatusText(status: ReceiptPrintSummary["status"]): string {
  switch (status) {
    case "printed":
      return t("receipts.print.status.printed");
    case "unknown":
      return t("receipts.print.status.unclear");
    default:
      return t("receipts.print.status.notPrinted");
  }
}

/** The receipt as an image, loaded when it is first needed; the picture is released with the block. */
function ReceiptImage({
  registerId,
  transactionId,
  alt,
}: {
  registerId: string;
  transactionId: string;
  alt: string;
}) {
  const api = usePosApi();
  const [state, setState] = useState<{ url: string } | "failed" | null>(null);
  useEffect(() => {
    let cancelled = false;
    let created: string | null = null;
    api.getReceiptImage(registerId, transactionId).then(
      (blob) => {
        if (cancelled) return;
        created = URL.createObjectURL(blob);
        setState({ url: created });
      },
      () => {
        if (!cancelled) setState("failed");
      },
    );
    return () => {
      cancelled = true;
      if (created) URL.revokeObjectURL(created);
    };
  }, [api, registerId, transactionId]);
  if (state === "failed") {
    return (
      <p role="alert" className={styles.note}>
        {t("receipts.image.failed")}
      </p>
    );
  }
  if (state === null) return <p className={styles.note}>{t("receipts.image.loading")}</p>;
  return <img className={styles.image} src={state.url} alt={alt} />;
}

export interface ReceiptBlockProps {
  registerId: string;
  transactionId: string;
  fiscal: TransactionFiscal;
  prints: ReceiptPrintSummary;
  /** "Beleg drucken" / "Belegkopie drucken"; the outcome is shown by the page's status bar. */
  onPrint: () => void;
}

/**
 * The block "Beleg" of a transaction's details (ui-routes.md "Kassa: transaction details"): receipt number, Kassen-ID, the
 * signature and print status, the print action (primary while no original was printed, otherwise outline "Belegkopie
 * drucken") and the collapsible "Beleg anzeigen" with the server-rendered image.
 */
export function ReceiptBlock({
  registerId,
  transactionId,
  fiscal,
  prints,
  onPrint,
}: ReceiptBlockProps) {
  const headingId = useId();
  const [imageRequested, setImageRequested] = useState(false);
  const printed = prints.status === "printed";
  const copies = Number(prints.copies);
  const number = fiscal.receiptNumber ?? "";
  return (
    <section className={styles.block} aria-labelledby={headingId}>
      <h2 id={headingId}>{t("receipts.block.title")}</h2>
      <dl className={styles.fields}>
        {fiscal.receiptNumber && (
          <div>
            <dt>{t("receipts.number.label")}</dt>
            <dd>{number}</dd>
          </div>
        )}
        {fiscal.cashBoxIdentification && (
          <div>
            <dt>{t("receipts.kassenId.label")}</dt>
            <dd>{fiscal.cashBoxIdentification}</dd>
          </div>
        )}
        <div>
          <dt>{t("receipts.signature.label")}</dt>
          <dd>{signatureText(fiscal)}</dd>
          {fiscal.outageReceipt && <dd>{t("receipts.outagePrinted")}</dd>}
        </div>
        <div>
          <dt>{t("receipts.print.label")}</dt>
          <dd>
            {printStatusText(prints.status)}
            {copies > 0 && ` · ${t("receipts.print.copies", { count: copies })}`}
          </dd>
        </div>
      </dl>
      <button
        type="button"
        tabIndex={0}
        className={printed ? styles.copyAction : styles.printAction}
        data-touch="primary"
        onClick={onPrint}
      >
        <PrinterIcon size={20} />
        {t(printed ? "receipts.print.copyAction" : "receipts.print.action")}
      </button>
      <Collapsible title={t("receipts.show")} level={3} onToggle={() => setImageRequested(true)}>
        {imageRequested && (
          <ReceiptImage
            registerId={registerId}
            transactionId={transactionId}
            alt={t("receipts.image.alt", { number })}
          />
        )}
      </Collapsible>
    </section>
  );
}
