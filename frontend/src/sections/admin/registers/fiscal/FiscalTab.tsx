import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useParams } from "react-router";
import { t } from "../../../../i18n/de";
import { BackLink } from "../../../../components/BackLink";
import { DetailsPlaceholder } from "../../../../components/DetailsParts";
import { StatusBar, type StatusMessage } from "../../../../components/StatusBar";
import { useDetails } from "../../../../components/useDetails";
import { RegisterTabs } from "../RegisterTabs";
import { FiscalConnectionStatus } from "./FiscalConnectionStatus";
import { FiscalExports } from "./FiscalExports";
import { FiscalGuide } from "./FiscalGuide";
import { FiscalOperation } from "./FiscalOperation";
import { FiscalRetire } from "./FiscalRetire";
import { FiscalStatusLine } from "./FiscalStatusLine";
import { FiscalWarnings } from "./FiscalWarnings";
import { FiscalYearly } from "./FiscalYearly";
import { SpecialReceiptsTable } from "./SpecialReceiptsTable";
import { printOutcome } from "./fiscalTexts";
import {
  useRegisterFiscal,
  type FiscalTabData,
  type SpecialReceiptResult,
} from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/** The print of the start receipt is asked every 500 ms for at most 25 s (research R23). */
const PRINT_POLL_MS = 500;
const PRINT_POLL_MAX_MS = 25_000;

const LIST = "/admin/kassen";

/**
 * Tab "Fiskalisierung" of a register (`/admin/kassen/:id/fiskalisierung`, `fiscal.manage`): the status line, the
 * warnings and the guide "Einrichtung" (ui-routes.md "Admin: Kassa › Fiskalisierung").
 *
 * Sections in order: "Betrieb" (`FiscalOperation`), "Jahresbelege" (`FiscalYearly`, with "Als geprüft markieren"),
 * "Sonderbelege" (`SpecialReceiptsTable`), "DEP-Export" (`FiscalExports`) and the danger zone "Außer Betrieb nehmen"
 * (`FiscalRetire`).
 */
export default function FiscalTab() {
  const { id = "" } = useParams();
  const { load, getPrint } = useRegisterFiscal();
  const read = useCallback((registerId: string) => load(registerId), [load]);
  const { state, refresh, retry } = useDetails<FiscalTabData>(read, id);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const [printing, setPrinting] = useState(false);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const alive = useRef(true);
  const headingId = useId();

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const name = state.status === "ready" ? state.details.name : null;
  useEffect(() => {
    document.title = name
      ? t("fiscal.pageTitle", { register: name })
      : t("registers.details.title");
  }, [name]);

  const copy = useCallback(async (value: string) => {
    try {
      await navigator.clipboard.writeText(value);
      setMessage({ tone: "success", text: t("fiscal.copied") });
    } catch {
      setMessage({ tone: "error", text: t("fiscal.copyFailed") });
    }
  }, []);

  /** Follows the print of the start receipt until it is final, then shows the outcome in the status bar. */
  const followPrint = useCallback(
    async (result: SpecialReceiptResult, kind: "start" | "null" | "stop" = "start") => {
      const number = result.fiscal.receiptNumber ?? String(result.number);
      setPrinting(true);
      const started = Date.now();
      let outcome: {
        outcome: "queued" | "pending" | "sent" | "failed" | "unknown";
        reason?: string | null;
      } = {
        outcome: result.receiptPrint.outcome,
      };
      try {
        while (alive.current) {
          try {
            outcome = await getPrint(id, result.receiptPrint.id);
          } catch {
            // A failed read is tried again until the time is up.
          }
          if (outcome.outcome !== "queued" && outcome.outcome !== "pending") break;
          if (Date.now() - started >= PRINT_POLL_MAX_MS) {
            outcome = { outcome: "unknown" };
            break;
          }
          await new Promise((resolve) => setTimeout(resolve, PRINT_POLL_MS));
        }
      } finally {
        if (alive.current) setPrinting(false);
      }
      if (alive.current) setMessage(printOutcome(outcome, number, kind));
    },
    [getPrint, id],
  );

  if (state.status !== "ready") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback={LIST}
        title={t("registers.tab.fiscal")}
        goneText={t("registers.details.gone")}
        onRetry={retry}
      />
    );
  }

  const { fiscal, settings, etag } = state.details;
  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <h1 id={headingId} className={styles.title}>
        {state.details.name}
      </h1>
      <RegisterTabs registerId={id} current="fiscal" />
      <FiscalConnectionStatus />
      <FiscalStatusLine fiscal={fiscal} onCopy={(value) => void copy(value)} />
      <FiscalWarnings registerId={id} fiscal={fiscal} />
      <FiscalGuide
        registerId={id}
        fiscal={fiscal}
        settings={settings}
        etag={etag}
        printing={printing}
        onChanged={refresh}
        onMessage={setMessage}
        onCopy={(value) => void copy(value)}
        onStartReceipt={(result) => void followPrint(result)}
      />
      <FiscalOperation
        registerId={id}
        fiscal={fiscal}
        onChanged={refresh}
        onMessage={setMessage}
        onRecorded={(result) => {
          refresh();
          void followPrint(result, "null");
        }}
      />
      <FiscalYearly registerId={id} fiscal={fiscal} onChanged={refresh} onMessage={setMessage} />
      <SpecialReceiptsTable
        registerId={id}
        printerName={fiscal.receiptPrinter?.name ?? null}
        onMessage={setMessage}
      />
      <FiscalExports registerId={id} fiscal={fiscal} onChanged={refresh} onMessage={setMessage} />
      <FiscalRetire
        registerId={id}
        name={state.details.name}
        fiscal={fiscal}
        onMessage={setMessage}
        onRecorded={(result) => {
          refresh();
          void followPrint(result, "stop");
        }}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
