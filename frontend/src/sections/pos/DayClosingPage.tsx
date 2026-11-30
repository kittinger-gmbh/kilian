import { useEffect, useId, useState, useSyncExternalStore, type KeyboardEvent } from "react";
import { useNavigate, useParams } from "react-router";
import { ApiError, ConflictError, NetworkError, SessionExpiredError } from "../../api/client";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import tableStyles from "../../components/ListTable.module.css";
import { NumberPad } from "../../components/NumberPad";
import { SegmentedControl } from "../../components/SegmentedControl";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { DenominationCount } from "./DenominationCount";
import { totalCents, type DenominationCounts } from "./denominations";
import { germanDate } from "./posFormat";
import type { RegisterOverview } from "./types";
import { usePosApi } from "./usePosApi";
import styles from "./DayClosingPage.module.css";
import { ViewState } from "../../components/ViewState";

type Mode = "total" | "denominations";

type Answer =
  | { status: "ready"; overview: RegisterOverview }
  | { status: "gone" }
  | { status: "error"; network: boolean; traceId?: string };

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
 * The day closing (`/kassa/:id/tagesabschluss`, feature 010, ui-routes.md "Day closing"): the day's figures, the target
 * ("Soll-Bestand"), the count as a total or by denomination, the difference and "Tag abschließen", enabled only when the
 * count equals the target. Only `counted` and `expectedLastNumber` are sent; a booking in between (`lastNumberChanged`)
 * refreshes the figures and asks for the count again.
 */
export function DayClosingPage() {
  const { id = "" } = useParams();
  const api = usePosApi();
  const navigate = useNavigate();
  const headingId = useId();
  const cardsId = useId();
  const coarse = useCoarsePointer();
  const [attempt, setAttempt] = useState(0);
  const [answer, setAnswer] = useState<Answer | null>(null);
  const [mode, setMode] = useState<Mode>("total");
  const [totalText, setTotalText] = useState("");
  const [counts, setCounts] = useState<DenominationCounts>({});
  const [padOpen, setPadOpen] = useState(false);
  const [padValue, setPadValue] = useState("");
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);

  useEffect(() => {
    let current = true;
    api.getOverview(id, { page: 1 }).then(
      (overview) => {
        if (current) setAnswer({ status: "ready", overview });
      },
      (error: unknown) => {
        if (!current || error instanceof SessionExpiredError) return;
        if (error instanceof ApiError && error.status === 404) {
          setAnswer({ status: "gone" });
          return;
        }
        setAnswer({
          status: "error",
          network: error instanceof NetworkError,
          traceId: error instanceof ApiError ? (error.traceId ?? undefined) : undefined,
        });
      },
    );
    return () => {
      current = false;
    };
  }, [api, id, attempt]);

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

  const { overview } = answer;
  const day = overview.day;
  if (!day || day.status !== "open") {
    return (
      <div data-density="touch">
        <ViewState kind="error" alert text={t("pos.refusal.noOpenDay")} />
      </div>
    );
  }
  const figures = day.figures;
  const targetCents = Math.round(figures.expectedBalance * 100);
  const countedCents = mode === "total" ? parseAmountCents(totalText) : totalCents(counts);
  const difference = countedCents === null ? null : countedCents - targetCents;
  const equal = difference === 0;

  const close = async () => {
    if (countedCents === null || !equal || busy) return;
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

  // Enter in a count field closes the day, as the button would (keyboard-only counting). close() ignores it while the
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
  };

  const closePad = () => {
    const parsed = parseAmountCents(padValue);
    setTotalText(parsed === null ? "" : amountText(parsed));
    setPadOpen(false);
  };

  return (
    <section className={styles.page} aria-labelledby={headingId} data-density="touch">
      <h1 id={headingId} className={styles.title}>
        {t("pos.closing.title", { date: germanDate(day.date) })}
      </h1>
      <dl className={styles.figures}>
        <Figure
          label={t("pos.overview.openingBalance")}
          value={formatEuro(figures.openingBalance)}
        />
        <Figure label={t("pos.overview.sales")} value={String(figures.salesCount)} />
        <Figure label={t("pos.overview.turnover")} value={formatEuro(figures.grossTurnover)} />
        <Figure label={t("pos.overview.deposits")} value={formatEuro(figures.deposits)} />
        <Figure label={t("pos.overview.withdrawals")} value={formatEuro(figures.withdrawals)} />
      </dl>
      <p className={styles.target}>
        {figures.cardCount > 0
          ? t("pos.closing.targetCash", { amount: formatEuro(figures.expectedBalance) })
          : t("pos.closing.target", { amount: formatEuro(figures.expectedBalance) })}
      </p>

      <section className={styles.cards} aria-labelledby={cardsId}>
        <h2 id={cardsId} className={styles.cardsTitle}>
          {t("pos.closing.cards.title")}
        </h2>
        <p className={styles.hint}>{t("pos.closing.cards.hint")}</p>
        {figures.cardPayments.length === 0 ? (
          <p className={styles.cardsEmpty}>{t("pos.closing.cards.empty")}</p>
        ) : (
          <table className={tableStyles.table} aria-labelledby={cardsId}>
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
                  <td className={tableStyles.labelled} data-label={t("pos.closing.cards.number")}>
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
                  <td className={tableStyles.labelled} data-label={t("pos.closing.cards.terminal")}>
                    {payment.terminalName}
                  </td>
                  <td className={tableStyles.labelled} data-label={t("pos.closing.cards.receipt")}>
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
      </section>

      <SegmentedControl
        label={t("pos.closing.mode")}
        options={[
          { value: "total", label: t("pos.closing.mode.total") },
          { value: "denominations", label: t("pos.closing.mode.denominations") },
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
        <DenominationCount counts={counts} onChange={setCounts} onEnter={() => void close()} />
      )}

      <div
        className={styles.bar}
        data-sticky-bar=""
        role="group"
        aria-label={t("pos.closing.title", { date: germanDate(day.date) })}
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
    </section>
  );
}

function Figure({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{value}</dd>
    </div>
  );
}
