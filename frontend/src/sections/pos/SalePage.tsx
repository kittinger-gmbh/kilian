import {
  useCallback,
  useEffect,
  useMemo,
  useReducer,
  useRef,
  useState,
  useSyncExternalStore,
} from "react";
import { Link, useBlocker, useParams } from "react-router";
import { CameraScanButton } from "../../components/camera/CameraScanButton";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { SearchIcon, UserSearchIcon } from "../../components/Icons";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { ArticleSearchDialog } from "../articles/ArticleSearchDialog";
import { formatEuro } from "../articles/formatEuro";
import type { Article } from "../articles/types";
import { BasketLines } from "./BasketLines";
import { CashMovementDialog } from "./CashMovementDialog";
import { CustomerBar } from "./CustomerBar";
import { CustomerSearchDialog } from "./CustomerSearchDialog";
import { DiscountDialog } from "./DiscountDialog";
import {
  basketFromSale,
  basketReducer,
  basketTotals,
  customerDiscountCents,
  initialBasket,
  stepCount,
  type BasketArticle,
} from "./basketReducer";
import {
  cardSoldMessage,
  markCardPaymentSeen,
  wasCardPaymentFollowed,
  wasCardPaymentSeen,
} from "./cardMessages";
import { writeLastRegister } from "./lastRegister";
import { newId } from "./newId";
import { PaymentStep } from "./PaymentStep";
import type {
  CardPayment,
  CardPaymentAnswer,
  CustomerSnapshot,
  PosArticle,
  Register,
  SaleInputWithCustomer,
  TillCustomer,
} from "./types";
import { useClosingsApi } from "./useClosingsApi";
import { useScan } from "./useScan";
import { useCardTerminal } from "./useCardTerminal";
import { usePosApi } from "./usePosApi";
import { RegisterBar } from "./RegisterBar";
import styles from "./SalePage.module.css";
import { ViewState } from "../../components/ViewState";

const WIDE_QUERY = "(min-width: 1024px)";
const COARSE_QUERY = "(pointer: coarse)";
const HIGHLIGHT_MS = 1500;

/** A media query as a boolean that follows the viewport. */
function useMedia(query: string): boolean {
  return useSyncExternalStore(
    (callback) => {
      const list = window.matchMedia(query);
      list.addEventListener("change", callback);
      return () => list.removeEventListener("change", callback);
    },
    () => window.matchMedia(query).matches,
  );
}

const euros = (cents: number) => formatEuro(cents / 100);

/** yyyy-MM-dd as dd.MM.yyyy. */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return year && month && day ? `${day}.${month}.${year}` : iso;
}

/** The stored sale request of a card payment that has not been recorded (`sale` is the request until the sale is settled). */
function storedSale(payment: CardPayment): SaleInputWithCustomer | null {
  const sale = payment.sale;
  return sale && "lines" in sale && !("number" in sale) ? sale : null;
}

/** The snapshot the sale keeps of a customer (contract `SaleCustomerInput`): the level can change meanwhile. */
function snapshotOf(customer: TillCustomer): CustomerSnapshot {
  return {
    id: customer.id,
    displayName: customer.displayName,
    discountLevelName: customer.discountLevel?.name ?? null,
    discountPercent: customer.discountLevel?.percent ?? 0,
  };
}

type RegisterState =
  { status: "loading" } | { status: "failed" } | { status: "ready"; register: Register };

/** The sales screen of a register (`/kassa/:id`); the basket is forgotten when another register is opened. */
export function SalePage() {
  const { id = "" } = useParams();
  return <SaleScreen key={id} registerId={id} />;
}

function SaleScreen({ registerId }: { registerId: string }) {
  const api = usePosApi();
  const wide = useMedia(WIDE_QUERY);
  const coarse = useMedia(COARSE_QUERY);
  const [state, dispatch] = useReducer(basketReducer, initialBasket);
  const [registerState, setRegisterState] = useState<RegisterState>({ status: "loading" });
  const [step, setStep] = useState<"basket" | "pay">("basket");
  const [keyboard, setKeyboard] = useState(false);
  const [text, setText] = useState("");
  const [search, setSearch] = useState<{ q: string } | null>(null);
  const [discardOpen, setDiscardOpen] = useState(false);
  const [discountOpen, setDiscountOpen] = useState(false);
  const [customerSearchOpen, setCustomerSearchOpen] = useState(false);
  const [cashKind, setCashKind] = useState<"deposit" | "withdrawal" | null>(null);
  const [notice, setNotice] = useState<StatusMessage | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const [highlightId, setHighlightId] = useState<string | null>(null);
  const [changeCents, setChangeCents] = useState<number | null>(null);
  // Feature 013: a card payment is starting or active (basket and navigation locked), and the payment found on opening.
  const [cardActive, setCardActive] = useState(false);
  const [resume, setResume] = useState<{
    saleId: string;
    payment: CardPayment;
    etag: string | null;
  } | null>(null);
  const [resumeChecked, setResumeChecked] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const stateRef = useRef(state);

  useEffect(() => {
    stateRef.current = state;
  }, [state]);

  useEffect(() => {
    let cancelled = false;
    api
      .getRegister(registerId)
      .then((register) => {
        if (!cancelled) {
          setRegisterState({ status: "ready", register });
          writeLastRegister(register.id);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setRegisterState({ status: "failed" });
        }
      });
    return () => {
      cancelled = true;
    };
  }, [api, registerId]);

  // Resume (FR-026): the register's current card payment is read before the screen is shown. An active one restores the basket
  // and the panel; an ended one of the last 10 minutes is shown once on this device.
  useEffect(() => {
    let cancelled = false;
    const restore = async (answer: CardPaymentAnswer) => {
      const { payment, etag } = answer;
      if (!payment.active && wasCardPaymentSeen(payment.id)) return;
      if (!payment.active) markCardPaymentSeen(payment.id);
      if (payment.status === "succeeded") {
        // The server keeps a settled payment for 10 minutes. Announce it only in the tab that followed it (a reload during
        // the payment); on another device or in a new tab it is no news and would read like a sale just made here.
        if (!wasCardPaymentFollowed(payment.id)) return;
        setNotice({ tone: "success", text: cardSoldMessage(payment) });
        return;
      }
      const sale = storedSale(payment);
      if (sale === null) return;
      const names = new Map<string, string>();
      await Promise.all(
        [...new Set(sale.lines.map((line) => line.articleId))].map((articleId) =>
          api.getArticleName(articleId).then(
            (name) => void names.set(articleId, name),
            () => undefined,
          ),
        ),
      );
      if (cancelled) return;
      // The stored request carries no customer name: the bar shows "Kunde" until another customer is linked.
      if (sale.customer) names.set(sale.customer.id, t("pos.customer.restoredName"));
      dispatch({
        type: "restore",
        state: basketFromSale(sale, names, t("pos.card.unknownArticle"), newId),
      });
      setResume({ saleId: sale.id, payment, etag });
      setStep("pay");
      // The name of the restored customer comes from the customer lookup; a failure keeps the fallback and the payment runs on.
      if (sale.customer) {
        const customerId = sale.customer.id;
        api.getCustomerName(customerId).then(
          (name) => {
            if (!cancelled) dispatch({ type: "setCustomerName", customerId, name });
          },
          () => undefined,
        );
      }
    };
    api
      .getCurrentCardPayment(registerId)
      .then((answer) => (answer && !cancelled ? restore(answer) : undefined))
      .catch(() => undefined)
      .finally(() => {
        if (!cancelled) setResumeChecked(true);
      });
    return () => {
      cancelled = true;
    };
  }, [api, registerId]);

  // The customer is locked while a card payment runs (FR-027); the reducer ignores changes then.
  const customerLocked = state.customerLocked ?? false;
  useEffect(() => {
    if (cardActive !== customerLocked) {
      dispatch({ type: "lockCustomer", locked: cardActive });
    }
  }, [cardActive, customerLocked]);

  useEffect(() => {
    if (highlightId === null) {
      return;
    }
    const timer = window.setTimeout(() => setHighlightId(null), HIGHLIGHT_MS);
    return () => window.clearTimeout(timer);
  }, [highlightId]);

  const register = registerState.status === "ready" ? registerState.register : null;
  const canSell =
    register !== null &&
    register.isActive &&
    register.dayStatus !== "closed" &&
    register.dayStatus !== "closingMissing";

  const focusScan = useCallback(() => inputRef.current?.focus(), []);

  // The scan field takes the focus when it appears and whenever the basket step is shown again. The field is mounted only
  // after the resume check (`resumeChecked`), so the effect runs again then.
  useEffect(() => {
    if (canSell && step === "basket" && resumeChecked) {
      focusScan();
    }
  }, [canSell, step, resumeChecked, focusScan]);

  const addArticle = useCallback(
    (
      article:
        | BasketArticle
        | (Omit<BasketArticle, "sellingPrice"> & { sellingPrice: number | null | undefined }),
    ) => {
      if (article.sellingPrice === null || article.sellingPrice === undefined) {
        setNotice({ tone: "error", text: t("pos.scan.noPrice", { name: article.name }) });
        return;
      }
      const existing = stateRef.current.lines.find((line) => line.articleId === article.id);
      const lineId = existing?.id ?? newId();
      const count = existing ? stepCount(existing.countTenths, 1) : 10;
      dispatch({
        type: "add",
        lineId,
        article: { ...article, sellingPrice: article.sellingPrice },
      });
      setHighlightId(lineId);
      setAnnouncement(
        t("pos.line.added", {
          name: article.name,
          count: String(count / 10).replace(".", ","),
        }),
      );
      setChangeCents(null);
      focusScan();
    },
    [focusScan],
  );

  const linkCustomer = useCallback(
    (customer: TillCustomer) => {
      dispatch({ type: "setCustomer", customer: snapshotOf(customer) });
      setChangeCents(null);
      setAnnouncement(t("pos.customer.linked", { name: customer.displayName }));
      focusScan();
    },
    [focusScan],
  );

  const scan = useScan({
    lookup: api.lookup,
    onAdd: (article: PosArticle) =>
      addArticle({
        id: article.id,
        name: article.name,
        ean: article.mainEan ?? null,
        sellingPrice: article.sellingPrice === null ? null : Number(article.sellingPrice),
        customerDiscountEligible: (article as { customerDiscountEligible?: boolean })
          .customerDiscountEligible,
      }),
    onSearch: (q) => setSearch({ q }),
    lookupCard: api.lookupCustomerCard,
    onCustomer: linkCustomer,
  });

  const pickFromSearch = (article: Article) => {
    setSearch(null);
    addArticle({
      id: article.id,
      name: article.name,
      ean: null,
      sellingPrice: article.sellingPrice,
      customerDiscountEligible: (article as { customerDiscountEligible?: boolean })
        .customerDiscountEligible,
    });
  };

  // Leaving the page (another route, another register) with lines asks first; a reload or close asks the browser.
  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) =>
      (state.lines.length > 0 || cardActive) && currentLocation.pathname !== nextLocation.pathname,
  );
  const guarded = state.lines.length > 0 || cardActive;
  // The card terminal is checked in the background from the first article on, so its status is fresh when the payment step opens.
  const { terminal: cardTerminal, checked: cardTerminalChecked } = useCardTerminal(
    registerId,
    register?.cardTerminal,
    register !== null && guarded,
  );
  useEffect(() => {
    if (!guarded) {
      return;
    }
    const warn = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [guarded]);

  const submitScan = () => {
    const input = text.trim();
    setText("");
    if (input !== "") {
      setChangeCents(null);
      setNotice(null);
      void scan.scan(input);
    }
  };

  const scanNode = useMemo<StatusMessage | null>(
    () =>
      scan.message
        ? {
            tone: "error",
            text: (
              <>
                {scan.message.text}
                {scan.message.advancedSearch && (
                  <>
                    {" "}
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.inlineAction}
                      onClick={() => {
                        scan.clearMessage();
                        setSearch({ q: "" });
                      }}
                    >
                      {t("pos.search.advanced")}
                    </button>
                  </>
                )}
              </>
            ),
          }
        : null,
    // The message object is replaced for every new message, which restarts the status bar.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [scan.message],
  );

  const dismissStatus = useCallback(() => {
    scan.clearMessage();
    setNotice(null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scan.clearMessage]);

  if (registerState.status === "loading" || !resumeChecked) {
    return (
      <div data-density="touch">
        <ViewState kind="loading" />
      </div>
    );
  }
  if (register === null) {
    return (
      <div data-density="touch">
        <ViewState kind="error" alert text={t("pos.sale.loadFailed")} />
      </div>
    );
  }

  const totals = basketTotals(state);
  const lineCount = state.lines.length;
  const customerDiscount = state.customer != null ? customerDiscountCents(state) : 0;
  const leaving = blocker.state === "blocked";
  const discountLabel =
    state.discount?.kind === "percent"
      ? `${String(state.discount.percent).replace(".", ",")} %`
      : state.discount
        ? euros(state.discount.cents)
        : "";

  const discardBody = t(lineCount === 1 ? "pos.leave.body.one" : "pos.leave.body", {
    count: lineCount,
  });
  const closeDiscard = () => {
    if (leaving) {
      blocker.reset();
    }
    setDiscardOpen(false);
    focusScan();
  };
  const confirmDiscard = () => {
    if (leaving) {
      blocker.proceed();
      return;
    }
    dispatch({ type: "discard" });
    setDiscardOpen(false);
    setStep("basket");
    setChangeCents(null);
    focusScan();
  };

  return (
    <div className={styles.page} data-layout={wide ? "split" : "stacked"} data-density="touch">
      <RegisterBar name={register.name} heading />

      {step === "pay" ? (
        <PaymentStep
          registerId={registerId}
          state={state}
          dispatch={dispatch}
          cardTerminal={cardTerminal}
          cardTerminalChecked={cardTerminalChecked}
          resume={resume ?? undefined}
          onCardActiveChange={setCardActive}
          onBack={() => {
            setResume(null);
            setStep("basket");
          }}
          onSold={(message, change) => {
            setResume(null);
            setStep("basket");
            scan.clearMessage();
            setNotice({ tone: "success", text: message });
            setChangeCents(change ?? null);
          }}
        />
      ) : (
        <div className={styles.grid}>
          <section className={styles.basket} aria-label={t("pos.sale.basket")}>
            {canSell ? (
              <div className={styles.scanRow}>
                <label className={styles.scanLabel} htmlFor="pos-scan">
                  {t("pos.scan.label")}
                </label>
                <div className={styles.scanControls}>
                  <input
                    id="pos-scan"
                    ref={inputRef}
                    type="text"
                    className={styles.scanInput}
                    data-touch="primary"
                    value={text}
                    inputMode={coarse && !keyboard ? "none" : "text"}
                    autoComplete="off"
                    autoCapitalize="off"
                    spellCheck={false}
                    onChange={(event) => setText(event.target.value)}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault();
                        submitScan();
                      }
                    }}
                  />
                  <CameraScanButton
                    mode="once"
                    onCode={(digits) => {
                      setChangeCents(null);
                      setNotice(null);
                      return scan.scan(digits);
                    }}
                    onClose={focusScan}
                  />
                  {coarse && (
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.tool}
                      aria-pressed={keyboard}
                      onClick={() => {
                        setKeyboard((value) => !value);
                        focusScan();
                      }}
                    >
                      {t("pos.scan.keyboard")}
                    </button>
                  )}
                  <button
                    type="button"
                    tabIndex={0}
                    className={styles.tool}
                    onClick={() => setSearch({ q: "" })}
                  >
                    <SearchIcon size={20} /> {t("pos.search.advanced")}
                  </button>
                  {state.customer == null && (
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.tool}
                      data-touch="primary"
                      onClick={() => setCustomerSearchOpen(true)}
                    >
                      <UserSearchIcon size={20} /> {t("pos.customer.search")}
                    </button>
                  )}
                </div>
              </div>
            ) : (
              <Banner
                register={register}
                registerId={registerId}
                onReopened={(date) =>
                  setRegisterState((current) =>
                    current.status === "ready"
                      ? {
                          status: "ready",
                          register: { ...current.register, dayStatus: "open", openDayDate: date },
                        }
                      : current,
                  )
                }
              />
            )}
            {state.customer != null && (
              <CustomerBar
                customer={state.customer}
                locked={customerLocked}
                onRemove={() => {
                  dispatch({ type: "removeCustomer" });
                  setAnnouncement(t("pos.customer.removed"));
                  focusScan();
                }}
                onReplace={linkCustomer}
              />
            )}
            {lineCount === 0 ? (
              <p className={styles.empty}>{t("pos.sale.empty")}</p>
            ) : (
              <BasketLines
                lines={state.lines}
                dispatch={dispatch}
                highlightId={highlightId}
                onDone={focusScan}
                customerLinked={state.customer != null}
              />
            )}
          </section>

          <section
            className={styles.panel}
            data-sticky-bar={wide ? undefined : ""}
            aria-label={t("pos.sale.sticky")}
          >
            <dl className={styles.totals}>
              <div className={styles.totalRow}>
                <dt>{t("pos.totals.subtotal")}</dt>
                <dd>{euros(totals.subtotalCents)}</dd>
              </div>
              {customerDiscount > 0 && (
                <div className={`${styles.totalRow} ${styles.customerRow}`}>
                  <dt>{t("pos.totals.customerDiscount")}</dt>
                  <dd>{t("pos.line.discountAmount", { amount: euros(customerDiscount) })}</dd>
                </div>
              )}
              {state.discount && (
                <div className={styles.totalRow}>
                  <dt>{t("pos.totals.discount", { label: discountLabel })}</dt>
                  <dd>
                    {t("pos.line.discountAmount", {
                      amount: euros(totals.transactionDiscountCents),
                    })}{" "}
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.inlineAction}
                      onClick={() => dispatch({ type: "setDiscount", discount: null })}
                    >
                      {t("pos.line.remove")}
                    </button>
                  </dd>
                </div>
              )}
              <div className={`${styles.totalRow} ${styles.sum}`}>
                <dt>{t("pos.totals.total")}</dt>
                <dd>{euros(totals.totalCents)}</dd>
              </div>
            </dl>
            <p className={styles.change} aria-live="polite">
              {changeCents !== null ? t("pos.pay.change", { amount: euros(changeCents) }) : ""}
            </p>
            <div className={styles.panelActions}>
              <button
                type="button"
                tabIndex={0}
                className={styles.pay}
                data-touch="primary"
                disabled={!canSell || lineCount === 0}
                onClick={() => setStep("pay")}
              >
                {t("pos.action.pay")}
              </button>
              <button
                type="button"
                tabIndex={0}
                className={styles.discard}
                disabled={lineCount === 0}
                onClick={() => setDiscardOpen(true)}
              >
                {t("pos.action.discard")}
              </button>
            </div>
            <div className={styles.panelActions}>
              <button
                type="button"
                tabIndex={0}
                className={`${styles.secondary} ${styles.saleDiscount}`}
                data-touch="primary"
                disabled={!canSell || lineCount === 0}
                onClick={() => setDiscountOpen(true)}
              >
                {t("pos.action.transactionDiscount")}
              </button>
              <button
                type="button"
                tabIndex={0}
                className={styles.secondary}
                disabled={!register.isActive || guarded}
                onClick={() => setCashKind("deposit")}
              >
                {t("pos.action.deposit")}
              </button>
              <button
                type="button"
                tabIndex={0}
                className={styles.secondary}
                disabled={!register.isActive || guarded}
                onClick={() => setCashKind("withdrawal")}
              >
                {t("pos.action.withdrawal")}
              </button>
            </div>
          </section>
        </div>
      )}

      <div className={styles.hidden} aria-live="polite">
        {announcement}
      </div>
      <StatusBar message={scanNode ?? notice} onDismiss={dismissStatus} />

      {search && (
        <ArticleSearchDialog
          initial={search.q === "" ? undefined : { q: search.q }}
          compact
          pickActiveOnly
          onPick={pickFromSearch}
          onClose={() => {
            setSearch(null);
            focusScan();
          }}
        />
      )}
      <CustomerSearchDialog
        open={customerSearchOpen}
        onPick={(customer) => {
          setCustomerSearchOpen(false);
          linkCustomer(customer);
        }}
        onClose={() => {
          setCustomerSearchOpen(false);
          focusScan();
        }}
      />
      <DiscountDialog
        open={discountOpen}
        subtotalCents={totals.subtotalCents}
        discount={state.discount}
        hasReturns={state.lines.some((line) => line.countTenths < 0)}
        onApply={(discount) => {
          dispatch({ type: "setDiscount", discount });
          setDiscountOpen(false);
          focusScan();
        }}
        onClose={() => {
          setDiscountOpen(false);
          focusScan();
        }}
      />
      <CashMovementDialog
        open={cashKind !== null}
        registerId={registerId}
        kind={cashKind ?? "deposit"}
        onClose={() => {
          setCashKind(null);
          focusScan();
        }}
        onSaved={(message) => {
          setCashKind(null);
          scan.clearMessage();
          setNotice({ tone: "success", text: message });
        }}
      />
      <ConfirmDialog
        open={leaving && cardActive}
        title={t("pos.card.leave.title")}
        body={<p>{t("pos.card.leave.body")}</p>}
        confirmLabel={t("pos.card.leave.confirm")}
        tone="neutral"
        onCancel={() => blocker.reset?.()}
        onConfirm={async () => {
          blocker.reset?.();
          return false;
        }}
      />
      <ConfirmDialog
        open={discardOpen || (leaving && !cardActive)}
        title={t("pos.leave.title")}
        body={<p>{discardBody}</p>}
        confirmLabel={t("pos.leave.confirm")}
        tone="danger"
        onCancel={closeDiscard}
        onConfirm={async () => {
          confirmDiscard();
          return false;
        }}
      />
    </div>
  );
}

/**
 * The register cannot sell: a banner instead of the scan field. A closed day offers "Tag wieder öffnen" when the server
 * allows it (`canReopen` of the overview's day); a missing closing opens the closing screen.
 */
function Banner({
  register,
  registerId,
  onReopened,
}: {
  register: Register;
  registerId: string;
  onReopened: (date: string) => void;
}) {
  if (!register.isActive) {
    return <p className={styles.banner}>{t("pos.refusal.registerInactive")}</p>;
  }
  if (register.dayStatus === "closingMissing") {
    return (
      <p className={styles.banner}>
        {t("pos.banner.closingMissing", {
          date: register.openDayDate ? germanDate(register.openDayDate) : "",
        })}{" "}
        <Link to={`/kassa/${encodeURIComponent(registerId)}/tagesabschluss`}>
          {t("pos.banner.toClosing")}
        </Link>
      </p>
    );
  }
  return <ClosedBanner registerId={registerId} onReopened={onReopened} />;
}

interface ClosedDay {
  closingId: string | null;
  canReopen: boolean;
  date: string;
}

/** The banner of a closed day; the day and the reopen permission come from the server's overview. */
function ClosedBanner({
  registerId,
  onReopened,
}: {
  registerId: string;
  onReopened: (date: string) => void;
}) {
  const api = usePosApi();
  const closingsApi = useClosingsApi();
  // `null` while loading; `"failed"` when the overview is not available (the banner then offers no reopen).
  const [day, setDay] = useState<ClosedDay | "failed" | null>(null);
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    let current = true;
    api.getOverview(registerId, { page: 1 }).then(
      (overview) => {
        if (!current) return;
        setDay(
          overview.day
            ? {
                closingId: overview.day.closingId ?? null,
                canReopen: overview.day.canReopen ?? false,
                date: overview.day.date,
              }
            : "failed",
        );
      },
      () => {
        if (current) setDay("failed");
      },
    );
    return () => {
      current = false;
    };
  }, [api, registerId]);

  if (day === null) {
    return <ViewState kind="loading" />;
  }
  const closingId = day === "failed" ? null : day.closingId;
  const reopenable = day !== "failed" && day.canReopen && closingId !== null;

  const confirmReopen = async (): Promise<boolean> => {
    if (day === "failed" || closingId === null) return false;
    try {
      await closingsApi.reopenClosing(registerId, closingId);
    } catch {
      // The confirmation stays open and shows the failure.
      return true;
    }
    setConfirming(false);
    onReopened(day.date);
    return false;
  };

  return (
    <div className={styles.banner}>
      <p className={styles.bannerText}>{t("pos.banner.closed")}</p>
      {reopenable && (
        <button
          type="button"
          tabIndex={0}
          className={styles.bannerAction}
          onClick={() => setConfirming(true)}
        >
          {t("pos.banner.reopen")}
        </button>
      )}
      <ConfirmDialog
        open={confirming}
        title={t("pos.closings.reopen.title")}
        body={<p>{t("pos.closings.reopen.body")}</p>}
        confirmLabel={t("pos.closings.reopen.confirm")}
        tone="accent"
        onCancel={() => setConfirming(false)}
        onConfirm={confirmReopen}
      />
    </div>
  );
}
