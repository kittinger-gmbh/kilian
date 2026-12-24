import {
  useCallback,
  useEffect,
  useId,
  useMemo,
  useState,
  useSyncExternalStore,
  type KeyboardEvent,
} from "react";
import { useLocation, useNavigate, useParams, useSearchParams } from "react-router";
import { ApiError, ConflictError, NetworkError, SessionExpiredError } from "../../api/client";
import { Badge } from "../../components/Badge";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { NumberPad } from "../../components/NumberPad";
import { SegmentedControl } from "../../components/SegmentedControl";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import { DayCalculation } from "./DayCalculation";
import { DenominationDialog } from "./DenominationDialog";
import { DENOMINATIONS, totalCents, type DenominationCounts } from "./denominations";
import { germanDate, germanMonthYear } from "./posFormat";
import { dayReportOutcome } from "./dayReportOutcome";
import { dayReportStatusMessage, receiptStatusMessage } from "./ReceiptOutcome";
import { useReceiptPrint } from "./useReceiptPrint";
import type { DayClosing, RegisterOverview, RegisterTransaction } from "./types";
import { useClosingsApi } from "./useClosingsApi";
import { usePosApi } from "./usePosApi";
import { RegisterBar } from "./RegisterBar";
import styles from "./DayClosingPage.module.css";
import { ViewState } from "../../components/ViewState";
import { amountText, euros, parseAmountCents, refusalText } from "./dayClosingFormat";
import { PAGE_SIZE, loadDayReview } from "./dayClosingData";
import {
  CardPaymentsCollapsible,
  MovementCollapsible,
  ReceiptsCollapsible,
  TaxTotalsCollapsible,
} from "./DayClosingTables";

type Mode = "total" | "denominations";

/** The two steps of the screen: the review of the day, then the count of the cash. */
type Step = "review" | "count";

type Answer =
  | {
      key: string;
      status: "ready";
      /** The overview of the receipts (sales and cancellations) of the page asked for. */
      overview: RegisterOverview;
      /** Every deposit and withdrawal of the day. */
      movements: RegisterTransaction[];
      /** The closing record of a closed day; null while unknown. */
      closing: DayClosing | null;
    }
  | { key: string; status: "gone" }
  | { key: string; status: "error"; network: boolean; traceId?: string };

const COARSE_QUERY = "(pointer: coarse)";

function useCoarsePointer(): boolean {
  return useSyncExternalStore(
    (callback) => {
      const list = window.matchMedia(COARSE_QUERY);
      list.addEventListener("change", callback);
      return () => list.removeEventListener("change", callback);
    },
    () => window.matchMedia(COARSE_QUERY).matches,
  );
}

/**
 * The day screen of a register (`/kassa/:id/tagesabschluss`, feature 014; it replaces the overview of feature 010): first the
 * review of the whole business day (the calculation of the Soll-Kassastand and the collapsed sections turnover per tax
 * rate, receipts with total, returns, discounts and the day's sums, card payments, deposits and withdrawals), then, on "Tag abschließen", the count (as a total or by denomination in a dialog), the difference
 * and the final "Tag abschließen", enabled only when the count equals the target ("Soll-Bestand"). A closed day is shown
 * read-only. The day and the receipts page live in the address (guideline 3d): `datum`, and `page` (left out on page 1).
 * Only `counted` and `expectedLastNumber` are sent when closing; a booking in between (`lastNumberChanged`) refreshes the
 * figures and asks for the count again.
 */
export function DayClosingPage() {
  const { id = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const date = params.get("datum") ?? undefined;
  const pageNumber = Number(params.get("page"));
  const page = Number.isInteger(pageNumber) && pageNumber >= 1 ? pageNumber : 1;
  const changePage = (next: number) => {
    const updated = new URLSearchParams(params);
    if (next > 1) {
      updated.set("page", String(next));
    } else {
      updated.delete("page");
    }
    setParams(updated, { replace: true });
  };
  // The state of the screen starts again when another day or register is asked for.
  return (
    <DayScreen
      key={`${id}|${date ?? ""}`}
      registerId={id}
      date={date}
      page={page}
      onPageChange={changePage}
    />
  );
}

function DayScreen({
  registerId,
  date,
  page,
  onPageChange,
}: {
  registerId: string;
  date?: string;
  page: number;
  onPageChange: (page: number) => void;
}) {
  const id = registerId;
  const api = usePosApi();
  const closingsApi = useClosingsApi();
  const navigate = useNavigate();
  const headingId = useId();
  const coarse = useCoarsePointer();
  // The link "Belege nicht gedruckt: {n}" of the sales screen and the tiles opens the section "Belege" (feature 012).
  const { hash } = useLocation();
  const [attempt, setAttempt] = useState(0);
  const [answer, setAnswer] = useState<Answer | null>(null);
  const [step, setStep] = useState<Step>("review");
  const [mode, setMode] = useState<Mode>("denominations");
  const [totalText, setTotalText] = useState("");
  const [counts, setCounts] = useState<DenominationCounts>({});
  const [countOpen, setCountOpen] = useState(false);
  const [padOpen, setPadOpen] = useState(false);
  const [padValue, setPadValue] = useState("");
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [reopening, setReopening] = useState(false);
  // The monthly or yearly receipt of a closing is printed before the page leaves: `pendingDay` is the closing's text
  // until the print settled, then the selection page shows it with the print's outcome.
  // The register's Bondrucker names itself in the print error texts; a print that ended refreshes the rows' print state.
  const printerName =
    answer?.status === "ready" ? (answer.overview.register.receiptPrinter?.name ?? null) : null;
  const receipt = useReceiptPrint(id, printerName, () => setAttempt((current) => current + 1));
  const [pendingDay, setPendingDay] = useState<string | null>(null);
  // "Tagesbericht drucken" (spec FR-029): the checkbox of the count step (off on every visit) and the outcome of the report.
  const reportHintId = useId();
  const [printReport, setPrintReport] = useState(false);
  const [reportNotice, setReportNotice] = useState<{
    outcome: ReturnType<typeof dayReportOutcome>;
    lead?: string;
  } | null>(null);
  const [reportBusy, setReportBusy] = useState(false);
  const { reprint } = receipt;
  const receiptNode = useMemo(
    () => receiptStatusMessage(receipt.state, (txId) => void reprint(txId)),
    [receipt.state, reprint],
  );
  const { clear: clearReceipt } = receipt;
  const dayDate = answer?.status === "ready" ? (answer.overview.day?.date ?? null) : null;
  /** "Tagesbericht drucken" of a closed day: prints the stored report and shows its outcome. */
  const printDay = useCallback(async () => {
    if (dayDate === null) return;
    clearReceipt();
    setReportBusy(true);
    try {
      const outcome = await api.printDayReport(id, dayDate);
      setReportNotice({ outcome: dayReportOutcome(outcome) });
    } catch (error) {
      if (error instanceof SessionExpiredError) return;
      const outcome =
        error instanceof ConflictError && error.code === "noReceiptPrinter"
          ? dayReportOutcome({ outcome: "failed", reason: "noReceiptPrinter" })
          : dayReportOutcome({ outcome: "unknown" });
      setReportNotice({ outcome });
    } finally {
      setReportBusy(false);
    }
  }, [api, id, dayDate, clearReceipt]);
  const reportNode = useMemo<StatusMessage | null>(
    () =>
      reportNotice
        ? dayReportStatusMessage(reportNotice.outcome, () => void printDay(), reportNotice.lead)
        : null,
    [reportNotice, printDay],
  );
  useEffect(() => {
    const state = receipt.state;
    if (pendingDay === null || state === null || state.phase !== "done") return;
    void navigate("/kassa", {
      state: { statusMessage: { tone: state.tone, text: `${pendingDay} ${state.text}` } },
    });
  }, [pendingDay, receipt.state, navigate]);
  // The request of this page and attempt; an answer for another request is not shown as the current one.
  const requestKey = `${page}|${attempt}`;

  useEffect(() => {
    let current = true;
    const key = `${page}|${attempt}`;
    loadDayReview(api, closingsApi, id, date, page).then(
      ({ overview, movements, closing }) => {
        if (current) setAnswer({ key, status: "ready", overview, movements, closing });
      },
      (error: unknown) => {
        if (!current || error instanceof SessionExpiredError) return;
        if (error instanceof ApiError && error.status === 404) {
          setAnswer({ key, status: "gone" });
          return;
        }
        setAnswer({
          key,
          status: "error",
          network: error instanceof NetworkError,
          traceId: error instanceof ApiError ? (error.traceId ?? undefined) : undefined,
        });
      },
    );
    return () => {
      current = false;
    };
  }, [api, closingsApi, id, date, page, attempt]);

  // The tab title names the register once the overview is known (ui-routes.md: "Tagesabschluss {Kassa} – KILIAN").
  const registerName = answer?.status === "ready" ? answer.overview.register.name : null;
  useEffect(() => {
    if (registerName !== null) {
      document.title = `${t("pos.closing.documentTitle", { register: registerName })} – KILIAN`;
    }
  }, [registerName]);

  if (answer === null) {
    return (
      <div data-density="touch">
        <ViewState kind="loading" />
      </div>
    );
  }
  if (answer.status === "gone") {
    return (
      <div data-density="touch">
        <ViewState kind="error" alert text={t("pos.overview.gone")} />
      </div>
    );
  }
  if (answer.status === "error") {
    return (
      <div data-density="touch">
        <ViewState
          kind="error"
          text={
            answer.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: answer.traceId ?? "-" })
          }
          onRetry={() => setAttempt((current) => current + 1)}
        />
      </div>
    );
  }

  const { overview, movements, closing } = answer;
  const day = overview.day;
  const figures = day?.figures ?? null;
  const hasPrinter = overview.register.receiptPrinter != null;
  const isOpen = day?.status === "open";
  const targetCents = figures ? Math.round(figures.expectedBalance * 100) : 0;
  const countedCents = mode === "total" ? parseAmountCents(totalText) : totalCents(counts);
  const difference = countedCents === null ? null : countedCents - targetCents;
  const equal = difference === 0;
  const dayStatus = !day
    ? t("pos.status.none")
    : day.status === "open"
      ? t("pos.overview.dayOpen")
      : t("pos.status.closed");
  const dayTitle = day ? germanDate(day.date) : "";

  const close = async () => {
    if (!figures || !day || countedCents === null || !equal || busy) return;
    setBusy(true);
    setFailed(false);
    try {
      // The counted denominations go along when they were counted (the report lists them, spec FR-029).
      const denominations =
        mode === "denominations"
          ? DENOMINATIONS.map((item) => ({
              value: item.cents / 100,
              count: counts[item.id] ?? 0,
            })).filter((item) => item.count > 0)
          : [];
      const result = await api.closeDay(id, {
        counted: countedCents / 100,
        expectedLastNumber: figures.lastNumber,
        ...(printReport && hasPrinter ? { printReport: true } : {}),
        ...(denominations.length > 0 ? { denominations } : {}),
      });
      const closedText = t("pos.closing.done", { date: germanDate(day.date) });
      const report = printReport && result.dayReport ? dayReportOutcome(result.dayReport) : null;
      // A printed report is part of the closing's text; one that failed keeps the person on the closed day with its retry.
      const dayText = report?.tone === "success" ? `${closedText} ${report.text}` : closedText;
      const reportFailed = report !== null && report.tone === "error";
      const period = result.periodReceipt;
      if (period?.receiptPrint) {
        // The page stays (busy) until the print settled; the effect above leaves with its outcome.
        setPendingDay(reportFailed ? `${dayText} ${report.text}` : dayText);
        receipt.follow({
          transactionId: period.transactionId,
          printId: period.receiptPrint.id,
          lead: dayText,
          successText:
            period.kind === "monthly"
              ? t("pos.closing.monthReceipt", { month: germanMonthYear(period.month) })
              : t("pos.closing.yearReceipt", { year: period.month.slice(0, 4) }),
        });
        return;
      }
      if (reportFailed) {
        setReportNotice({ outcome: report, lead: closedText });
        setStep("review");
        setBusy(false);
        setAttempt((current) => current + 1);
        return;
      }
      void navigate("/kassa", {
        state: { statusMessage: { tone: "success", text: dayText } },
      });
    } catch (error) {
      if (error instanceof SessionExpiredError) return;
      if (error instanceof ConflictError) {
        setRefusal(refusalText(error));
        if (error.code === "lastNumberChanged") {
          setAttempt((current) => current + 1);
        }
      } else {
        setFailed(true);
      }
      setBusy(false);
    }
  };

  // Enter in the total field closes the day, as the button would (keyboard-only counting). close() ignores it while the
  // count differs from the target or a closing is already under way.
  const submitOnEnter = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter" && !event.nativeEvent.isComposing) {
      event.preventDefault();
      void close();
    }
  };

  const changeMode = (next: Mode) => {
    if (next === "total" && mode === "denominations") {
      setTotalText(amountText(totalCents(counts)));
    }
    setMode(next);
    setCountOpen(next === "denominations");
  };

  // Starting the count opens the denomination dialog at once when that is the mode (the default), so counting begins faster.
  const startCount = () => {
    // The report is asked for again on every visit of the count step.
    setPrintReport(false);
    setStep("count");
    setCountOpen(mode === "denominations");
  };

  const closePad = () => {
    const parsed = parseAmountCents(padValue);
    setTotalText(parsed === null ? "" : amountText(parsed));
    setPadOpen(false);
  };

  const confirmReopen = async (): Promise<boolean> => {
    if (!day?.closingId) return false;
    try {
      await closingsApi.reopenClosing(id, day.closingId);
    } catch {
      // The confirmation stays open and shows the failure.
      return true;
    }
    setReopening(false);
    setAttempt((current) => current + 1);
    startCount();
    return false;
  };

  // The row's print button: the outcome is in the status bar.
  const printRow = (transactionId: string) => {
    setReportNotice(null);
    void reprint(transactionId);
  };
  const deposits = movements.filter((movement) => movement.kind === "deposit");
  const withdrawals = movements.filter((movement) => movement.kind === "withdrawal");
  const pageCount = Math.max(1, Math.ceil(overview.totalCount / PAGE_SIZE));

  const refusalDialog = (
    <ConfirmDialog
      open={refusal !== null}
      title={t("pos.closing.refusal.title")}
      body={<p>{refusal}</p>}
      confirmLabel={t("pos.refusal.close")}
      tone="neutral"
      onCancel={() => setRefusal(null)}
      onConfirm={async () => {
        setRefusal(null);
        return false;
      }}
    />
  );

  // ------------------------------------------------------------------ the count step
  if (step === "count" && isOpen && figures && day) {
    return (
      <section className={styles.page} aria-labelledby={headingId} data-density="touch">
        <RegisterBar name={overview.register.name} />
        <h1 id={headingId} className={styles.title}>
          {t("pos.closing.title", { date: dayTitle })}
        </h1>
        <p>
          <button
            type="button"
            tabIndex={0}
            className={styles.back}
            onClick={() => {
              setCountOpen(false);
              setStep("review");
            }}
          >
            {t("pos.closing.backToReview")}
          </button>
        </p>
        <p className={styles.target}>
          {figures.cardCount > 0
            ? t("pos.closing.targetCash", { amount: formatEuro(figures.expectedBalance) })
            : t("pos.closing.target", { amount: formatEuro(figures.expectedBalance) })}
        </p>

        <SegmentedControl
          label={t("pos.closing.mode")}
          options={[
            { value: "denominations", label: t("pos.closing.mode.denominations") },
            { value: "total", label: t("pos.closing.mode.total") },
          ]}
          value={mode}
          onChange={changeMode}
        />

        {mode === "total" ? (
          <div className={styles.totalField}>
            <label htmlFor="closing-total">{t("pos.closing.total")}</label>
            <input
              id="closing-total"
              type="text"
              className={styles.totalInput}
              inputMode={coarse ? "none" : "decimal"}
              autoComplete="off"
              readOnly={coarse}
              value={totalText}
              placeholder="0,00"
              onKeyDown={submitOnEnter}
              onClick={
                coarse
                  ? () => {
                      setPadValue(totalText);
                      setPadOpen(true);
                    }
                  : undefined
              }
              onChange={(event) => {
                const text = event.target.value;
                if (text === "" || parseAmountCents(text) !== null || /^\d+[.,]$/.test(text)) {
                  setTotalText(text);
                }
              }}
            />
          </div>
        ) : (
          <div className={styles.countSummary}>
            <p className={styles.countTotal}>{euros(totalCents(counts))}</p>
            <button
              type="button"
              tabIndex={0}
              className={styles.countButton}
              data-touch="primary"
              onClick={() => setCountOpen(true)}
            >
              {totalCents(counts) === 0 ? t("pos.closing.count.open") : t("pos.closing.count.edit")}
            </button>
          </div>
        )}
        <DenominationDialog
          open={mode === "denominations" && countOpen}
          counts={counts}
          onChange={setCounts}
          onClose={() => setCountOpen(false)}
        />

        <div
          className={styles.bar}
          data-sticky-bar=""
          role="group"
          aria-label={t("pos.closing.title", { date: dayTitle })}
        >
          <p className={styles.counted}>
            {t("pos.closing.counted", { amount: euros(countedCents ?? 0) })}
          </p>
          {difference !== null && (
            <p className={equal ? styles.equal : styles.different} role="status">
              {equal
                ? t("pos.closing.equal")
                : difference < 0
                  ? t("pos.closing.short", { amount: euros(-difference) })
                  : t("pos.closing.over", { amount: euros(difference) })}
            </p>
          )}
          {difference !== null && !equal && <p className={styles.hint}>{t("pos.closing.hint")}</p>}
          {failed && (
            <p className={styles.different} role="alert">
              {t("error.network.body")}
            </p>
          )}
          <div className={styles.reportOption}>
            <label className={styles.reportLabel}>
              <input
                type="checkbox"
                checked={printReport && hasPrinter}
                disabled={!hasPrinter || busy}
                aria-describedby={reportHintId}
                onChange={(event) => setPrintReport(event.target.checked)}
              />
              {t("pos.closing.printReport")}
            </label>
            <p id={reportHintId} className={styles.hint}>
              {hasPrinter ? t("pos.closing.printReport.hint") : t("pos.refusal.noReceiptPrinter")}
            </p>
          </div>
          <button
            type="button"
            tabIndex={0}
            className={styles.submit}
            data-touch="primary"
            disabled={!equal || busy}
            onClick={() => void close()}
          >
            {t("pos.closing.submit")}
          </button>
        </div>

        <NumberPad
          open={padOpen}
          title={t("pos.closing.total")}
          value={padValue}
          onChange={setPadValue}
          onClose={closePad}
        />
        {refusalDialog}
      </section>
    );
  }

  // ------------------------------------------------------------------ the review step
  return (
    <section
      className={styles.page}
      aria-labelledby={headingId}
      aria-busy={answer.key !== requestKey}
      data-density="touch"
    >
      <RegisterBar name={overview.register.name} />
      <h1 id={headingId} className={styles.title}>
        {day
          ? t("pos.closing.title", { date: dayTitle })
          : t("pos.closing.documentTitle", { register: overview.register.name })}
      </h1>
      <p className={styles.dayLine}>
        <span className={styles.dayStatus}>{dayStatus}</span>
      </p>

      {figures !== null && (
        <DayCalculation
          figures={figures}
          depositCount={deposits.length}
          withdrawalCount={withdrawals.length}
        />
      )}

      {isOpen && (
        <div className={styles.reviewActions}>
          <button
            type="button"
            tabIndex={0}
            className={styles.submit}
            data-touch="primary"
            onClick={startCount}
          >
            {t("pos.closing.submit")}
          </button>
        </div>
      )}
      {day?.status === "closed" && day.canReopen && day.closingId && (
        <div className={styles.reviewActions}>
          <button
            type="button"
            tabIndex={0}
            className={styles.countButton}
            data-touch="primary"
            onClick={() => setReopening(true)}
          >
            {t("pos.banner.reopen")}
          </button>
        </div>
      )}
      {day?.status === "closed" && (
        <div className={styles.reviewActions}>
          <button
            type="button"
            tabIndex={0}
            className={styles.countButton}
            data-touch="primary"
            disabled={reportBusy}
            onClick={() => void printDay()}
          >
            {t("pos.closing.printReport")}
          </button>
        </div>
      )}
      {closing && (
        <p className={styles.record}>
          {t("pos.closing.record", {
            counted: formatEuro(closing.counted),
            expected: formatEuro(closing.expected),
            person: closing.closedBy,
            time: `${formatTime(closing.closedAt)}`,
          })}{" "}
          {closing.reopenedAt !== null && <Badge>{t("pos.closings.reopened")}</Badge>}
        </p>
      )}

      {figures !== null && <TaxTotalsCollapsible figures={figures} />}

      <ReceiptsCollapsible
        registerId={id}
        overview={overview}
        figures={figures}
        pageCount={pageCount}
        onPageChange={onPageChange}
        onPrint={printRow}
        defaultOpen={hash === "#belege"}
      />
      {figures !== null && (
        <>
          <CardPaymentsCollapsible figures={figures} />
          <MovementCollapsible
            registerId={id}
            title={t("pos.overview.deposits")}
            items={deposits}
            onPrint={printRow}
          />
          <MovementCollapsible
            registerId={id}
            title={t("pos.overview.withdrawals")}
            items={withdrawals}
            onPrint={printRow}
          />
        </>
      )}

      <ConfirmDialog
        open={reopening}
        title={t("pos.closings.reopen.title")}
        body={<p>{t("pos.closings.reopen.body")}</p>}
        confirmLabel={t("pos.closings.reopen.confirm")}
        tone="accent"
        onCancel={() => setReopening(false)}
        onConfirm={confirmReopen}
      />
      {refusalDialog}
      <StatusBar
        message={receiptNode ?? reportNode}
        onDismiss={() => {
          receipt.dismiss();
          setReportNotice(null);
        }}
      />
    </section>
  );
}
