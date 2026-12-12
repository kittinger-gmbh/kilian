import { useEffect, useId, useState, useSyncExternalStore, type KeyboardEvent } from "react";
import { Link, useNavigate, useParams, useSearchParams } from "react-router";
import { ApiError, ConflictError, NetworkError, SessionExpiredError } from "../../api/client";
import { Badge } from "../../components/Badge";
import { Collapsible } from "../../components/Collapsible";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import tableStyles from "../../components/ListTable.module.css";
import { NumberPad } from "../../components/NumberPad";
import { SegmentedControl } from "../../components/SegmentedControl";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import { DayCalculation } from "./DayCalculation";
import { DenominationDialog } from "./DenominationDialog";
import { totalCents, type DenominationCounts } from "./denominations";
import { Pagination } from "../../components/Pagination";
import { formatRate, germanDate } from "./posFormat";
import type { DayClosing, RegisterOverview, RegisterTransaction, TransactionKind } from "./types";
import { useClosingsApi } from "./useClosingsApi";
import { usePosApi } from "./usePosApi";
import { RegisterBar } from "./RegisterBar";
import styles from "./DayClosingPage.module.css";
import { ViewState } from "../../components/ViewState";

type Mode = "total" | "denominations";

/** The two steps of the screen: the review of the day, then the count of the cash. */
type Step = "review" | "count";

/** Receipts per page (contract: paged 50, newest first). */
const PAGE_SIZE = 50;

const KIND_KEY: Record<
  TransactionKind,
  "pos.kind.sale" | "pos.kind.cancellation" | "pos.kind.deposit" | "pos.kind.withdrawal"
> = {
  sale: "pos.kind.sale",
  cancellation: "pos.kind.cancellation",
  deposit: "pos.kind.deposit",
  withdrawal: "pos.kind.withdrawal",
};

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

/** Reads a typed euro amount ("165,6", "165.60") into cents; null when it is no amount. */
function parseAmountCents(text: string): number | null {
  const match = /^(\d{1,7})(?:[.,](\d{0,2}))?$/.exec(text.trim());
  return match ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0")) : null;
}

/** Cents as the text of the total field ("165,60"). */
const amountText = (cents: number) => formatEuro(cents / 100).replace(/[^\d,]/g, "");

const euros = (cents: number) => formatEuro(cents / 100);

/** The German text of a refusal (409) of the closing. */
function refusalText(error: ConflictError): string {
  switch (error.code) {
    case "lastNumberChanged":
      return t("pos.refusal.lastNumberChanged");
    case "noOpenDay":
      return t("pos.refusal.noOpenDay");
    case "countMismatch":
      return t("pos.closing.hint");
    case "cardPaymentRunning":
      return t("pos.refusal.cardPaymentRunning");
    default:
      return t("pos.refusal.other");
  }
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

/** Every deposit and withdrawal of the day: the pages of `group=cashMovements` until all are read. */
async function loadMovements(
  api: ReturnType<typeof usePosApi>,
  registerId: string,
  date: string | undefined,
  first: RegisterOverview,
): Promise<RegisterTransaction[]> {
  const all = [...first.transactions];
  for (let next = first.page + 1; all.length < first.totalCount && next < 1000; next += 1) {
    const more = await api.getOverview(registerId, { date, page: next, group: "cashMovements" });
    if (more.transactions.length === 0) break;
    all.push(...more.transactions);
  }
  return all;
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
  // The request of this page and attempt; an answer for another request is not shown as the current one.
  const requestKey = `${page}|${attempt}`;

  useEffect(() => {
    let current = true;
    const key = `${page}|${attempt}`;
    (async () => {
      const overview = await api.getOverview(id, { date, page, group: "receipts" });
      const movementsFirst = await api.getOverview(id, { date, page: 1, group: "cashMovements" });
      const movements = await loadMovements(api, id, date, movementsFirst);
      let closing: DayClosing | null = null;
      const closingId = overview.day?.status === "closed" ? overview.day.closingId : null;
      if (closingId) {
        for (let next = 1; closing === null && next < 100; next += 1) {
          const list = await closingsApi.listClosings(id, next);
          closing = list.items.find((item) => item.id === closingId) ?? null;
          if (list.items.length === 0 || next * PAGE_SIZE >= list.totalCount) break;
        }
      }
      return { overview, movements, closing };
    })().then(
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
      await api.closeDay(id, {
        counted: countedCents / 100,
        expectedLastNumber: figures.lastNumber,
      });
      void navigate("/kassa", {
        state: {
          statusMessage: {
            tone: "success",
            text: t("pos.closing.done", { date: germanDate(day.date) }),
          },
        },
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

  const deposits = movements.filter((movement) => movement.kind === "deposit");
  const withdrawals = movements.filter((movement) => movement.kind === "withdrawal");
  const sum = (items: RegisterTransaction[]) =>
    items.reduce((total, item) => total + item.amount, 0);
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
  const detailsLink = (transaction: RegisterTransaction) => (
    <Link
      className={styles.numberLink}
      to={`/kassa/${encodeURIComponent(id)}/buchungen/${encodeURIComponent(transaction.id)}`}
    >
      {transaction.number}
    </Link>
  );

  const movementSection = (title: string, items: RegisterTransaction[]) => (
    <Collapsible title={`${title} (${items.length}) · ${euros(Math.round(sum(items) * 100))}`}>
      {items.length === 0 ? (
        <p className={styles.cardsEmpty}>{t("pos.closing.section.empty")}</p>
      ) : (
        <table className={tableStyles.table} aria-label={title}>
          <thead>
            <tr>
              <th scope="col">{t("pos.tx.number")}</th>
              <th scope="col">{t("pos.tx.time")}</th>
              <th scope="col" className={tableStyles.numeric}>
                {t("pos.tx.amount")}
              </th>
              <th scope="col">{t("pos.tx.reason")}</th>
              <th scope="col">{t("pos.tx.person")}</th>
            </tr>
          </thead>
          <tbody>
            {items.map((transaction) => (
              <tr key={transaction.id}>
                <td data-label={t("pos.tx.number")}>{detailsLink(transaction)}</td>
                <td className={tableStyles.labelled} data-label={t("pos.tx.time")}>
                  {formatTime(transaction.recordedAt)}
                </td>
                <td
                  className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                  data-label={t("pos.tx.amount")}
                >
                  {formatEuro(transaction.amount)}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.tx.reason")}>
                  {transaction.reason ?? "–"}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.tx.person")}>
                  {transaction.recordedBy}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Collapsible>
  );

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

      {figures !== null && (
        <>
          <Collapsible title={t("pos.overview.taxTable")}>
            <table className={tableStyles.table} aria-label={t("pos.overview.taxTable")}>
              <thead>
                <tr>
                  <th scope="col">{t("pos.tax.rate")}</th>
                  <th scope="col" className={tableStyles.numeric}>
                    {t("pos.tax.gross")}
                  </th>
                  <th scope="col" className={tableStyles.numeric}>
                    {t("pos.tax.net")}
                  </th>
                  <th scope="col" className={tableStyles.numeric}>
                    {t("pos.tax.tax")}
                  </th>
                </tr>
              </thead>
              <tbody>
                {figures.taxTotals.map((total) => (
                  <tr key={total.taxRate}>
                    <td className={tableStyles.labelled} data-label={t("pos.tax.rate")}>
                      {formatRate(Number(total.taxRate))}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("pos.tax.gross")}>
                      {formatEuro(total.gross)}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("pos.tax.net")}>
                      {formatEuro(total.net)}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("pos.tax.tax")}>
                      {formatEuro(total.tax)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Collapsible>
        </>
      )}

      <Collapsible title={`${t("pos.closing.receipts")} (${overview.totalCount})`}>
        {overview.transactions.length === 0 ? (
          <p className={styles.cardsEmpty}>{t("pos.closing.section.empty")}</p>
        ) : (
          <>
            <table className={tableStyles.table} aria-label={t("pos.closing.receipts")}>
              <colgroup>
                <col className={styles.colNumber} />
                <col className={styles.colTime} />
                <col />
                <col className={styles.colAmount} />
                <col className={styles.colAmount} />
                <col className={styles.colAmount} />
                <col />
                <col />
              </colgroup>
              <thead>
                <tr>
                  <th scope="col">{t("pos.tx.number")}</th>
                  <th scope="col">{t("pos.tx.time")}</th>
                  <th scope="col">{t("pos.tx.kind")}</th>
                  <th scope="col" className={tableStyles.numeric}>
                    {t("pos.tx.amount")}
                  </th>
                  <th scope="col" className={tableStyles.numeric}>
                    {t("pos.overview.returns")}
                  </th>
                  <th scope="col" className={tableStyles.numeric}>
                    {t("pos.overview.discounts")}
                  </th>
                  <th scope="col">{t("pos.tx.person")}</th>
                  <th scope="col">{t("pos.tx.paymentMethod")}</th>
                </tr>
              </thead>
              <tbody>
                {overview.transactions.map((transaction) => (
                  <tr key={transaction.id}>
                    <td data-label={t("pos.tx.number")}>{detailsLink(transaction)}</td>
                    <td className={tableStyles.labelled} data-label={t("pos.tx.time")}>
                      {formatTime(transaction.recordedAt)}
                    </td>
                    <td className={tableStyles.labelled} data-label={t("pos.tx.kind")}>
                      <span>{t(KIND_KEY[transaction.kind])}</span>
                      {transaction.cancelledBy !== null && (
                        <>
                          {" "}
                          <Badge tone="danger">{t("pos.tx.cancelled")}</Badge>
                        </>
                      )}
                    </td>
                    <td
                      className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                      data-label={t("pos.tx.amount")}
                    >
                      {optionalEuro(transaction.total ?? transaction.amount)}
                    </td>
                    <td
                      className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                      data-label={t("pos.overview.returns")}
                    >
                      {optionalEuro(transaction.returnsTotal)}
                    </td>
                    <td
                      className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                      data-label={t("pos.overview.discounts")}
                    >
                      {optionalEuro(transaction.discountsTotal)}
                    </td>
                    <td className={tableStyles.labelled} data-label={t("pos.tx.person")}>
                      {transaction.recordedBy}
                    </td>
                    <td className={tableStyles.labelled} data-label={t("pos.tx.paymentMethod")}>
                      {paymentMethodText(transaction.paymentMethod)}
                    </td>
                  </tr>
                ))}
              </tbody>
              {figures !== null && (
                // The sums of the whole day, not of this page (the list is paged).
                <tfoot>
                  <tr>
                    <th scope="row" colSpan={3}>
                      {t("pos.closing.receipts.total")}
                    </th>
                    <td className={tableStyles.numeric} data-label={t("pos.tx.amount")}>
                      {formatEuro(figures.grossTurnover)}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("pos.overview.returns")}>
                      {formatEuro(figures.returnsTotal)}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("pos.overview.discounts")}>
                      {formatEuro(figures.discountsTotal)}
                    </td>
                    <td colSpan={2} />
                  </tr>
                </tfoot>
              )}
            </table>
            <Pagination page={overview.page} pageCount={pageCount} onPageChange={onPageChange} />
          </>
        )}
      </Collapsible>
      {figures !== null && (
        <>
          <Collapsible
            title={`${t("pos.closing.cards.title")} (${figures.cardPayments.length}) · ${formatEuro(figures.cardTurnover)}`}
            className={styles.cards}
          >
            <p className={styles.hint}>{t("pos.closing.cards.hint")}</p>
            {figures.cardPayments.length === 0 ? (
              <p className={styles.cardsEmpty}>{t("pos.closing.cards.empty")}</p>
            ) : (
              <table className={tableStyles.table} aria-label={t("pos.closing.cards.title")}>
                <colgroup>
                  <col className={styles.colTime} />
                  <col className={styles.colNumber} />
                  <col />
                  <col className={styles.colAmount} />
                  <col />
                  <col />
                </colgroup>
                <thead>
                  <tr>
                    <th scope="col">{t("pos.closing.cards.time")}</th>
                    <th scope="col">{t("pos.closing.cards.number")}</th>
                    <th scope="col">{t("pos.closing.cards.kind")}</th>
                    <th scope="col" className={tableStyles.numeric}>
                      {t("pos.closing.cards.amount")}
                    </th>
                    <th scope="col">{t("pos.closing.cards.terminal")}</th>
                    <th scope="col">{t("pos.closing.cards.receipt")}</th>
                  </tr>
                </thead>
                <tbody>
                  {figures.cardPayments.map((payment) => (
                    <tr key={`${payment.kind}-${payment.number}`}>
                      <td className={tableStyles.labelled} data-label={t("pos.closing.cards.time")}>
                        {formatTime(payment.recordedAt)}
                      </td>
                      <td
                        className={tableStyles.labelled}
                        data-label={t("pos.closing.cards.number")}
                      >
                        {payment.number}
                      </td>
                      <td className={tableStyles.labelled} data-label={t("pos.closing.cards.kind")}>
                        {payment.kind === "cancellation"
                          ? t("pos.kind.cancellation")
                          : t("pos.kind.sale")}
                      </td>
                      <td
                        className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                        data-label={t("pos.closing.cards.amount")}
                      >
                        {formatEuro(payment.amount)}
                      </td>
                      <td
                        className={tableStyles.labelled}
                        data-label={t("pos.closing.cards.terminal")}
                      >
                        {payment.terminalName}
                      </td>
                      <td
                        className={tableStyles.labelled}
                        data-label={t("pos.closing.cards.receipt")}
                      >
                        {payment.transactionCode ?? "–"}
                      </td>
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr>
                    <th scope="row" colSpan={3}>
                      {t("pos.closing.cards.total")}
                    </th>
                    <td className={tableStyles.numeric}>{formatEuro(figures.cardTurnover)}</td>
                    <td colSpan={2} />
                  </tr>
                </tfoot>
              </table>
            )}
          </Collapsible>
          {movementSection(t("pos.overview.deposits"), deposits)}
          {movementSection(t("pos.overview.withdrawals"), withdrawals)}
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
    </section>
  );
}

/** The payment method of a transaction ("Zahlart"); a transaction without one shows a dash. */
function paymentMethodText(method: RegisterTransaction["paymentMethod"]): string {
  switch (method) {
    case "cash":
      return t("pos.tx.paymentMethod.cash");
    case "card":
      return t("pos.tx.paymentMethod.card");
    case "cashAndCard":
      return t("pos.tx.paymentMethod.cashAndCard");
    default:
      return "–";
  }
}

/** An optional amount of the receipt list (generated as `number | string | null`); a dash without one. */
function optionalEuro(value: number | string | null | undefined): string {
  return value === null || value === undefined ? "–" : formatEuro(Number(value));
}
