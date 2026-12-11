import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { Badge } from "../../components/Badge";
import buttonStyles from "../../components/Button.module.css";
import { BackLink } from "../../components/BackLink";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { DetailsPlaceholder, detailsStyles, Fields } from "../../components/DetailsParts";
import { formatDate, formatTime } from "../../components/formatStamp";
import { HistorySection, type HistoryEntry, type Stamp } from "../../components/HistoryList";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { useDetails } from "../../components/useDetails";
import { de, t, type MessageKey } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { formatEuro } from "../articles/formatEuro";
import { handedOver } from "../articles/handedOver";
import articleStyles from "../articles/ArticleDetailsPage.module.css";
import { labelSentToText } from "../labels/labelTexts";
import { CardBarcode } from "./cardBarcode";
import { CardLabelDialog } from "./CardLabelDialog";
import { groupCardNumber } from "./cardNumber";
import {
  closedCustomerTexts,
  customerConfirmTexts,
  customerDoneText,
  type CustomerConfirmKind,
} from "./confirmTexts";
import { CustomerSales } from "./CustomerSales";
import { ReplaceCardDialog } from "./ReplaceCardDialog";
import { useCustomerApi, type CustomerActionResult } from "./useCustomers";
import type { CustomerDetails } from "./types";
import styles from "./CustomerDetailsPage.module.css";

const LIST = "/kunden";

/** The history labels of the customer fields (ui-routes: "Verlauf"). */
const HISTORY_FORMAT = {
  fieldLabels: {
    firstName: t("customers.form.firstName"),
    lastName: t("customers.form.lastName"),
    street: t("customers.form.street"),
    houseNumber: t("customers.form.houseNumber"),
    plz: t("customers.form.plz"),
    place: t("customers.form.place"),
    email: t("customers.form.email"),
    phone: t("customers.form.phone"),
    discountLevel: t("customers.form.level"),
    cardNumber: t("customers.form.cardNumber"),
  },
  formatValue: (field: string, value: HistoryEntry["changes"][number]["new"]) => {
    if (field === "cardNumber" && typeof value === "string") return groupCardNumber(value);
    if (value === null) return "";
    return typeof value === "object" ? JSON.stringify(value) : String(value);
  },
  eventLabel: (event: HistoryEntry["event"]) => {
    const key = `common.history.event.${event}`;
    return key in de ? t(key as MessageKey) : event;
  },
};

function stampText(stamp: Stamp): string {
  const params = { date: formatDate(stamp.at), time: formatTime(stamp.at) };
  return stamp.by
    ? t("common.details.stamp", { ...params, name: stamp.by })
    : t("common.history.entry.when", params);
}

/** A labelled group of the data block (as the article details, guidelines 3a). */
function Group({ title, children }: { title: string; children: ReactNode }) {
  const headingId = useId();
  return (
    <section className={articleStyles.group} aria-labelledby={headingId}>
      <h2 id={headingId} className={articleStyles.groupTitle}>
        {title}
      </h2>
      {children}
    </section>
  );
}

/** The terms of one group, each term above its value. */
function Terms({ items }: { items: readonly (readonly [string, ReactNode])[] }) {
  return (
    <dl className={articleStyles.terms}>
      {items.map(([term, value]) => (
        <div key={term}>
          <dt>{term}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

/** A calendar date from the API ("2029-03-05") as the German form "05.03.2029". */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return `${day}.${month}.${year}`;
}

/** The customer's level as text, or "Keine Rabattstufe". */
function levelText(customer: CustomerDetails): string {
  const level = customer.discountLevel;
  if (!level) return t("customers.level.none");
  return t("customers.level.option", {
    name: level.name,
    percent: String(Number(level.percent)).replace(".", ","),
  });
}

/** One customer (`/kunden/:id`): the groups, the card as digits and barcode, and the history. */
export function CustomerDetailsPage() {
  const { id = "" } = useParams();
  const { read, history, setActive, remove, anonymise, replaceCard } = useCustomerApi();
  const { hasPermission } = useSession();
  const load = useCallback((customerId: string) => read(customerId), [read]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const headingId = useId();
  const navigate = useNavigate();
  const location = useLocation();
  const [message, setMessage] = useState<StatusMessage | null>(() => handedOver(location.state));
  const [printing, setPrinting] = useState(false);
  // The action awaiting its confirmation, and the card replacement dialog.
  const [pending, setPending] = useState<CustomerConfirmKind | null>(null);
  const [replacing, setReplacing] = useState(false);
  // The customer as the last action returned it, with the ETag of that response (the next If-Match).
  const [saved, setSaved] = useState<{
    id: string;
    customer: CustomerDetails;
    etag: string;
  } | null>(null);
  // Counts the actions that changed the customer; the history and the sales are read again on each.
  const [changes, setChanges] = useState(0);
  const dismissMessage = () => setMessage(null);

  // A message handed over by the form is shown once: the address is replaced without it.
  useEffect(() => {
    if (handedOver(location.state)) {
      void navigate(`${location.pathname}${location.search}`, { replace: true, state: null });
    }
  }, [location, navigate]);

  const loaded = state.status === "ready" ? state.details : null;
  const current =
    saved?.id === id ? saved : loaded ? { id, customer: loaded.customer, etag: loaded.etag } : null;
  const customer = current?.customer ?? null;
  const etag = current?.etag ?? "";
  const anonymised = customer?.status === "anonymised";
  const name = customer
    ? anonymised
      ? t("customers.details.anonymised")
      : customer.displayName
    : null;
  useEffect(() => {
    document.title = `${name ?? t("customers.details.loadingTitle")} – KILIAN`;
  }, [name]);

  if (!customer) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("customers.details.loadingTitle")}
        goneText={t("customers.gone")}
        onRetry={retry}
      />
    );
  }

  const active = customer.status === "active";
  const canEdit = hasPermission("customers.edit");
  const canPrint = hasPermission("labels.print");
  // The retention date is for the holders of customers.manage only (the API sends null to the others).
  const canManage = hasPermission("customers.manage");
  const title = anonymised
    ? t("customers.details.anonymisedTitle", { number: String(customer.number) })
    : customer.displayName;
  const revenue = Number(customer.revenue);
  const salesCount = Number(customer.salesCount);
  const hasSales = customer.hasSales;
  const confirmName = { name: customer.displayName, number: customer.number };
  // Header actions by status and permission (ui-routes "Customer details"); an anonymised customer has none.
  const canDeactivate = !anonymised && canEdit;
  const canDelete = !anonymised && canEdit && !hasSales;
  const canAnonymise = !anonymised && canManage && hasSales;
  const canReplaceCard = active && canManage;

  /** Shows a refusal or conflict: a gone customer goes back to the list, otherwise the page is read again. */
  const refusal = (result: CustomerActionResult) => {
    if (result.kind === "gone") {
      void navigate(LIST, {
        state: { statusMessage: { tone: "error", text: t("customers.gone") } },
      });
      return;
    }
    setMessage({
      tone: "warning",
      text: t(result.kind === "conflict" ? "customers.conflict" : "customers.refused"),
    });
    setSaved(null);
    refresh();
  };

  /** A done action: the customer it returned is shown and the history and sales are read again. */
  const accept = (result: Extract<CustomerActionResult, { kind: "done" }>) => {
    if (result.customer) setSaved({ id, customer: result.customer, etag: result.etag });
    setChanges((count) => count + 1);
  };

  /** Runs the confirmed action; resolves `true` when the dialog must stay open (network failure, retry possible). */
  const confirmPending = async (): Promise<boolean> => {
    if (pending === null) return false;
    const kind = pending;
    const result =
      kind === "delete"
        ? await remove(id, etag)
        : kind === "anonymise"
          ? await anonymise(id, etag)
          : await setActive(id, kind === "reactivate", etag);
    if (result.kind === "failed") return true;
    setPending(null);
    if (result.kind === "done" && kind === "delete") {
      void navigate(LIST, {
        state: { statusMessage: { tone: "success", text: customerDoneText(kind, confirmName) } },
      });
    } else if (result.kind === "done") {
      accept(result);
      setMessage({ tone: "success", text: customerDoneText(kind, confirmName) });
    } else {
      refusal(result);
    }
    return false;
  };

  /** Replaces the card; a taken number is answered inside the dialog, which then stays open. */
  const replaceCardNumber = async (cardNumber: string | null): Promise<CustomerActionResult> => {
    const result = await replaceCard(id, cardNumber, etag);
    if (
      result.kind === "cardNumberTaken" ||
      result.kind === "invalid" ||
      result.kind === "failed"
    ) {
      return result;
    }
    setReplacing(false);
    if (result.kind === "done") {
      accept(result);
      const number = result.customer?.cardNumber;
      if (number) {
        setMessage({
          tone: "success",
          text: t("customers.cardNumber.assigned", { number: groupCardNumber(number) }),
        });
      }
    } else {
      refusal(result);
    }
    return result;
  };

  return (
    <section className={detailsStyles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <div className={detailsStyles.titleRow}>
        <h1 id={headingId} className={detailsStyles.title}>
          <span>{title}</span>
          {customer.status !== "active" && (
            <>
              {" "}
              <Badge>
                {anonymised ? t("customers.details.anonymisedBadge") : t("common.status.inactive")}
              </Badge>
            </>
          )}
        </h1>
        <div className={detailsStyles.actions}>
          {active && canEdit && (
            <Link
              to={`${LIST}/${encodeURIComponent(id)}/bearbeiten`}
              className={`${buttonStyles.button} ${buttonStyles.secondary}`}
            >
              {t("customers.action.edit")}
            </Link>
          )}
          {active && canPrint && customer.cardNumber && (
            <button
              type="button"
              tabIndex={0}
              className={`${buttonStyles.button} ${buttonStyles.secondary}`}
              onClick={() => setPrinting(true)}
            >
              {t("customers.action.printCard")}
            </button>
          )}
          {canDeactivate && (
            <button
              type="button"
              tabIndex={0}
              className={`${buttonStyles.button} ${buttonStyles.secondary}`}
              onClick={() => setPending(active ? "deactivate" : "reactivate")}
            >
              {active ? t("customers.action.deactivate") : t("customers.action.reactivate")}
            </button>
          )}
          {canDelete && (
            <button
              type="button"
              tabIndex={0}
              className={`${buttonStyles.button} ${buttonStyles.secondary}`}
              onClick={() => setPending("delete")}
            >
              {t("customers.action.delete")}
            </button>
          )}
          {canAnonymise && (
            <button
              type="button"
              tabIndex={0}
              className={`${buttonStyles.button} ${buttonStyles.secondary}`}
              onClick={() => setPending("anonymise")}
            >
              {t("customers.action.anonymise")}
            </button>
          )}
          {canReplaceCard && (
            <button
              type="button"
              tabIndex={0}
              className={`${buttonStyles.button} ${buttonStyles.secondary}`}
              onClick={() => setReplacing(true)}
            >
              {t("customers.action.replaceCard")}
            </button>
          )}
        </div>
      </div>
      {customer.status === "deactivated" && (
        <p className={articleStyles.muted}>{t("customers.details.inactiveNote")}</p>
      )}
      <div className={articleStyles.groups}>
        {!anonymised && (
          <>
            <Group title={t("customers.group.person")}>
              <Terms
                items={[
                  [t("customers.form.firstName"), customer.firstName ?? "—"],
                  [t("customers.form.lastName"), customer.lastName ?? "—"],
                ]}
              />
            </Group>
            <Group title={t("customers.group.address")}>
              <p className={styles.address}>
                <span className={styles.addressLine}>
                  {`${customer.street ?? ""} ${customer.houseNumber ?? ""}`.trim() || "—"}
                </span>
                <span className={styles.addressLine}>
                  {`${customer.plz ?? ""} ${customer.place ?? ""}`.trim() || "—"}
                </span>
              </p>
            </Group>
            <Group title={t("customers.group.contact")}>
              <Terms
                items={[
                  [t("customers.form.email"), customer.email ?? "—"],
                  [t("customers.form.phone"), customer.phone ?? "—"],
                ]}
              />
            </Group>
          </>
        )}
        <Group title={t("customers.group.card")}>
          {customer.cardNumber && (
            <>
              <p className={styles.cardNumber}>{groupCardNumber(customer.cardNumber)}</p>
              <CardBarcode number={customer.cardNumber} />
            </>
          )}
          <Terms items={[[t("customers.form.level"), levelText(customer)]]} />
        </Group>
        <Group title={t("customers.group.revenue")}>
          <p>{t("customers.details.revenue", { amount: formatEuro(revenue) })}</p>
          <p>
            {salesCount === 1
              ? t("customers.details.salesCount.one")
              : t("customers.details.salesCount", { count: salesCount })}
          </p>
          {canManage && customer.retentionDueOn && (
            <p>
              {t("customers.details.retentionDue", {
                date: germanDate(customer.retentionDueOn),
              })}
            </p>
          )}
        </Group>
      </div>
      <CustomerSales customerId={id} refreshKey={`${id}:${version}:${changes}`} />
      <div className={detailsStyles.stamps} role="group" aria-label={t("common.details.stamps")}>
        <Fields
          items={[
            [t("common.details.created"), stampText(customer.created)],
            [t("common.details.lastChanged"), stampText(customer.changed)],
          ]}
        />
      </div>
      <HistorySection
        collapsible
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}:${changes}`}
        {...HISTORY_FORMAT}
      />
      {printing && customer.cardNumber && (
        <CardLabelDialog
          customerId={id}
          customerName={customer.displayName}
          cardNumber={customer.cardNumber}
          onClose={() => setPrinting(false)}
          onPrinted={(result) => {
            setPrinting(false);
            setMessage({
              tone: "success",
              text: labelSentToText(result.labelCount, result.customerName, result.printerName),
            });
          }}
        />
      )}
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? customerConfirmTexts(pending, confirmName) : closedCustomerTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      {replacing && (
        <ReplaceCardDialog onCancel={() => setReplacing(false)} onSubmit={replaceCardNumber} />
      )}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
