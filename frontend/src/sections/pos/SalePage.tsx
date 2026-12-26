import { useCallback, useEffect, useMemo, useReducer, useRef, useState } from "react";
import { Link, useBlocker, useParams } from "react-router";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { AlertTriangleIcon } from "../../components/Icons";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { ArticleSearchDialog } from "../articles/ArticleSearchDialog";
import type { Article } from "../articles/types";
import { BasketLines } from "./BasketLines";
import { CashMovementDialog } from "./CashMovementDialog";
import { CommissionDialog } from "./CommissionDialog";
import { CustomerBar } from "./CustomerBar";
import { CustomerSearchDialog } from "./CustomerSearchDialog";
import { DiscountDialog } from "./DiscountDialog";
import { NullReceiptDialog } from "./NullReceiptDialog";
import { OutageBanner } from "./OutageBanner";
import {
  basketReducer,
  basketTotals,
  customerDiscountCents,
  initialBasket,
  isPriceBelowDiscount,
  matchingLine,
  stepCount,
  type BasketArticle,
} from "./basketReducer";
import { newId } from "./newId";
import { PaymentStep, type SoldReceipt } from "./PaymentStep";
import { PriceDialog } from "./PriceDialog";
import { receiptStatusMessage } from "./ReceiptOutcome";
import { useReceiptPrint } from "./useReceiptPrint";
import receiptStyles from "./ReceiptOutcome.module.css";
import type { CommissionArticle, CustomerSnapshot, PosArticle, TillCustomer } from "./types";
import { useScan } from "./useScan";
import { useCardResume } from "./useCardResume";
import { useCardTerminal } from "./useCardTerminal";
import { useMedia } from "./useMedia";
import { usePosApi } from "./usePosApi";
import { useRegister } from "./useRegister";
import { RegisterBar } from "./RegisterBar";
import { SaleBanner } from "./SaleBanner";
import { SalePanel } from "./SalePanel";
import { ScanRow } from "./ScanRow";
import styles from "./SalePage.module.css";
import { ViewState } from "../../components/ViewState";

const WIDE_QUERY = "(min-width: 1024px)";
const COARSE_QUERY = "(pointer: coarse)";
const HIGHLIGHT_MS = 1500;
/** The hint under the cash buttons while a sale is open; linked to them by `aria-describedby` (feature 012). */
const BLOCKED_HINT_ID = "pos-blocked-hint";

/** An article that is added; a commission article may come without a price, which is then asked for. */
type AddedArticle = Omit<BasketArticle, "sellingPrice"> & {
  sellingPrice: number | null | undefined;
};

/** What the price dialog is open for: an article to add, or an entered price to correct. */
type PriceRequest = { kind: "add"; article: AddedArticle } | { kind: "change"; lineId: string };

/** The snapshot the sale keeps of a customer (contract `SaleCustomerInput`): the level can change meanwhile. */
function snapshotOf(customer: TillCustomer): CustomerSnapshot {
  return {
    id: customer.id,
    displayName: customer.displayName,
    discountLevelName: customer.discountLevel?.name ?? null,
    discountPercent: customer.discountLevel?.percent ?? 0,
  };
}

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
  const [registerState, setRegisterState] = useRegister(registerId);
  const [step, setStep] = useState<"basket" | "pay">("basket");
  const [search, setSearch] = useState<{ q: string } | null>(null);
  const [discardOpen, setDiscardOpen] = useState(false);
  const [discountOpen, setDiscountOpen] = useState(false);
  const [customerSearchOpen, setCustomerSearchOpen] = useState(false);
  const [commissionOpen, setCommissionOpen] = useState(false);
  // Feature 017: the price dialog, and whether the scan field gets the focus once no such dialog is open any more.
  const [priceRequest, setPriceRequest] = useState<PriceRequest | null>(null);
  const scanFocusDue = useRef(false);
  const [cashKind, setCashKind] = useState<"deposit" | "withdrawal" | null>(null);
  const [nullOpen, setNullOpen] = useState(false);
  const [notice, setNotice] = useState<StatusMessage | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const [highlightId, setHighlightId] = useState<string | null>(null);
  const [changeCents, setChangeCents] = useState<number | null>(null);
  // Feature 013: a card payment is starting or active (basket and navigation locked), and the payment found on opening.
  const [cardActive, setCardActive] = useState(false);
  const { resume, setResume, resumeChecked } = useCardResume(
    registerId,
    dispatch,
    setNotice,
    setStep,
  );
  const inputRef = useRef<HTMLInputElement>(null);
  const stateRef = useRef(state);

  useEffect(() => {
    stateRef.current = state;
  }, [state]);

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
  // The register is read again after a sale and after a print ended: "Belege nicht gedruckt: {n}" comes from it.
  const refreshRegister = useCallback(() => {
    api.getRegister(registerId).then(
      (fresh) =>
        setRegisterState((current) =>
          current.status === "ready" ? { status: "ready", register: fresh } : current,
        ),
      () => undefined,
    );
  }, [api, registerId, setRegisterState]);
  const receipt = useReceiptPrint(
    registerId,
    register?.receiptPrinter?.name ?? null,
    refreshRegister,
  );
  const showNotice = useCallback(
    (next: StatusMessage | null) => {
      receipt.clear();
      setNotice(next);
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [receipt.clear],
  );
  const receiptNode = useMemo(
    () => receiptStatusMessage(receipt.state, (id) => void receipt.reprint(id)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [receipt.state, receipt.reprint],
  );
  // Feature 012: a register that is not fiscalized sells nothing (blocking banner, ui-routes.md "Kassa: selection page").
  const notFiscalized = register?.fiscal.status === "notFiscalized";
  const canSell =
    register !== null &&
    register.isActive &&
    register.dayStatus !== "closed" &&
    register.dayStatus !== "closingMissing" &&
    !notFiscalized;

  const focusScan = useCallback(() => inputRef.current?.focus(), []);

  // The scan field takes the focus when it appears and whenever the basket step is shown again. The field is mounted only
  // after the resume check (`resumeChecked`), so the effect runs again then.
  useEffect(() => {
    if (canSell && step === "basket" && resumeChecked) {
      focusScan();
    }
  }, [canSell, step, resumeChecked, focusScan]);

  // Closing "Kommissionsware" or the price dialog returns to the scan field, not to the element that opened it. This runs
  // after the dialogs' own effects (child effects run first), and only then is the field focusable again: the page is
  // inert while a dialog is modal.
  const modalOpen = commissionOpen || priceRequest !== null;
  useEffect(() => {
    if (!modalOpen && scanFocusDue.current) {
      scanFocusDue.current = false;
      focusScan();
    }
  }, [modalOpen, focusScan]);

  const addArticle = useCallback(
    (article: AddedArticle) => {
      const { sellingPrice } = article;
      if (sellingPrice === null || sellingPrice === undefined) {
        if (article.isCommission) {
          setPriceRequest({ kind: "add", article });
        } else {
          setNotice({ tone: "error", text: t("pos.scan.noPrice", { name: article.name }) });
        }
        return;
      }
      const priced = { ...article, sellingPrice };
      const existing = matchingLine(stateRef.current.lines, priced);
      const lineId = existing?.id ?? newId();
      const count = existing ? stepCount(existing.countTenths, 1) : 10;
      dispatch({ type: "add", lineId, article: priced });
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
        customerDiscountEligible: article.customerDiscountEligible,
        isCommission: article.isCommission,
      }),
    onSearch: (q) => setSearch({ q }),
    // Features 012 and 017: no scan while a cash, null receipt, Kommissionsware or price dialog is open.
    paused: cashKind !== null || nullOpen || modalOpen,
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
      customerDiscountEligible: article.customerDiscountEligible,
      isCommission: article.isCommission,
    });
  };

  const closeCommission = () => {
    scanFocusDue.current = true;
    setCommissionOpen(false);
  };

  const pickCommission = (article: CommissionArticle) => {
    // Without a price the list stays open under the price dialog, so that cancel shows it again (US3).
    if (article.sellingPrice !== null) {
      closeCommission();
    }
    addArticle({
      id: article.id,
      name: article.name,
      ean: null,
      sellingPrice: article.sellingPrice === null ? null : Number(article.sellingPrice),
      customerDiscountEligible: article.customerDiscountEligible,
      isCommission: true,
    });
  };

  const applyPrice = (cents: number) => {
    scanFocusDue.current = true;
    setPriceRequest(null);
    if (priceRequest?.kind === "change") {
      dispatch({ type: "setUnitPrice", lineId: priceRequest.lineId, cents });
      setChangeCents(null);
    } else if (priceRequest) {
      setCommissionOpen(false);
      addArticle({ ...priceRequest.article, sellingPrice: cents / 100, priceEntered: true });
    }
  };

  // Cancel returns to where the dialog was opened: the article list or the price button keep the focus the dialog gives
  // back; after a scan or a search it is the scan field.
  const cancelPrice = () => {
    scanFocusDue.current = priceRequest?.kind === "add" && !commissionOpen;
    setPriceRequest(null);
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
    receipt.dismiss();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scan.clearMessage, receipt.dismiss]);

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

  const priceLine =
    priceRequest?.kind === "change"
      ? state.lines.find((line) => line.id === priceRequest.lineId)
      : undefined;
  const totals = basketTotals(state);
  const lineCount = state.lines.length;
  const customerDiscount = state.customer != null ? customerDiscountCents(state) : 0;
  const leaving = blocker.state === "blocked";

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
      {Number(register.fiscal.receiptsNotPrinted) > 0 && (
        <p className={receiptStyles.notPrinted}>
          <AlertTriangleIcon size={20} />
          <Link to={`/kassa/${encodeURIComponent(registerId)}/tagesabschluss#belege`}>
            {t("pos.receipts.notPrinted", { count: Number(register.fiscal.receiptsNotPrinted) })}
          </Link>
        </p>
      )}
      {register.fiscal.outageKind && register.fiscal.outageSince && (
        <OutageBanner
          kind={register.fiscal.outageKind}
          since={register.fiscal.outageSince}
          onNullReceipt={() => setNullOpen(true)}
        />
      )}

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
          printerReady={register.fiscal.printerReady}
          onSold={(message, change, sold?: SoldReceipt) => {
            setResume(null);
            setStep("basket");
            scan.clearMessage();
            if (sold?.printId) {
              setNotice(null);
              receipt.follow({
                transactionId: sold.transactionId,
                printId: sold.printId,
                lead: message,
              });
            } else if (sold) {
              setNotice(null);
              receipt.offer(sold.transactionId, message);
            } else {
              showNotice({ tone: "success", text: message });
            }
            setChangeCents(change ?? null);
            refreshRegister();
          }}
        />
      ) : (
        <div className={styles.grid}>
          <section className={styles.basket} aria-label={t("pos.sale.basket")}>
            {canSell ? (
              <ScanRow
                inputRef={inputRef}
                coarse={coarse}
                customerLinked={state.customer != null}
                focusScan={focusScan}
                onSubmit={(input) => {
                  setChangeCents(null);
                  setNotice(null);
                  void scan.scan(input);
                }}
                onCode={(digits) => {
                  setChangeCents(null);
                  setNotice(null);
                  return scan.scan(digits);
                }}
                onSearch={() => setSearch({ q: "" })}
                onCommission={() => {
                  setChangeCents(null);
                  setNotice(null);
                  scan.clearMessage();
                  setCommissionOpen(true);
                }}
                onCustomerSearch={() => setCustomerSearchOpen(true)}
              />
            ) : notFiscalized ? (
              <p role="alert" className={styles.banner}>
                {t("pos.select.banner.notFiscalized")}
              </p>
            ) : (
              <SaleBanner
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
                onChangePrice={(lineId) => setPriceRequest({ kind: "change", lineId })}
                customerLinked={state.customer != null}
              />
            )}
          </section>

          <SalePanel
            wide={wide}
            totals={totals}
            customerDiscount={customerDiscount}
            discount={state.discount}
            changeCents={changeCents}
            lineCount={lineCount}
            canSell={canSell}
            registerActive={register.isActive}
            guarded={guarded}
            dispatch={dispatch}
            onPay={() => setStep("pay")}
            onDiscard={() => setDiscardOpen(true)}
            onDiscount={() => setDiscountOpen(true)}
            onCash={setCashKind}
            onNullReceipt={() => setNullOpen(true)}
            blockedHintId={BLOCKED_HINT_ID}
          />
        </div>
      )}

      <div className={styles.hidden} aria-live="polite">
        {announcement}
      </div>
      <StatusBar message={scanNode ?? receiptNode ?? notice} onDismiss={dismissStatus} />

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
      <CommissionDialog open={commissionOpen} onPick={pickCommission} onClose={closeCommission} />
      <PriceDialog
        open={priceRequest !== null}
        name={priceRequest?.kind === "add" ? priceRequest.article.name : (priceLine?.name ?? "")}
        initialCents={priceLine?.unitPriceCents}
        check={(cents) =>
          priceLine && isPriceBelowDiscount(priceLine, cents) ? t("pos.price.belowDiscount") : null
        }
        onApply={applyPrice}
        onClose={cancelPrice}
      />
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
        onSaved={(message, transactionId) => {
          setCashKind(null);
          scan.clearMessage();
          // Nothing is printed for a deposit or withdrawal on its own (FR-027): "Beleg drucken" is offered with the message.
          if (transactionId) {
            setNotice(null);
            receipt.offer(transactionId, message, "success");
          } else {
            showNotice({ tone: "success", text: message });
          }
        }}
      />
      <NullReceiptDialog
        open={nullOpen}
        registerId={registerId}
        onClose={() => {
          setNullOpen(false);
          focusScan();
        }}
        onSaved={(result) => {
          setNullOpen(false);
          scan.clearMessage();
          setNotice(null);
          // The null receipt is printed like any receipt: its print is followed in the status bar; a repeat is "Beleg drucken".
          receipt.follow({
            transactionId: result.transactionId,
            printId: result.receiptPrint.id,
            successText: t("pos.nullReceipt.done", {
              number: result.fiscal.receiptNumber ?? String(result.number),
            }),
          });
          refreshRegister();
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
