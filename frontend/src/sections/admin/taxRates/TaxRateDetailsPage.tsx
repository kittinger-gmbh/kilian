import { useCallback, useEffect, useId, useState } from "react";
import { useNavigate, useParams } from "react-router";
import type { components } from "../../../api/schema";
import { useResourceApi } from "../../../api/useResourceApi";
import { BackLink } from "../../../components/BackLink";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import {
  DetailsHeader,
  DetailsPlaceholder,
  StatusAndStamps,
  detailsStyles as styles,
} from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { PauseCircleIcon, RotateCcwIcon, TrashIcon } from "../../../components/Icons";
import { RelatedLinks } from "../../../components/RelatedLinks";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { useDetails } from "../../../components/useDetails";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { closedTexts, confirmTexts, type TaxRateConfirmKind } from "./confirmTexts";
import { formatPercentage } from "./formatPercentage";
import { taxRateHistoryFormat } from "./taxRateHistory";

type Dto = components["schemas"]["TaxRateDetails"];

const LIST = "/admin/steuersaetze";
/** The 409 refusals this page shows a text for. */
const REFUSALS = ["inUse"];

/** Read-only details of one tax rate (`/admin/steuersaetze/:id`) with its accounts and history. */
export default function TaxRateDetailsPage() {
  const { id = "" } = useParams();
  const { get, history, setActive, remove } = useResourceApi("/api/tax-rates", REFUSALS);
  const navigate = useNavigate();
  const load = useCallback((rateId: string) => get<Dto>(rateId), [get]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const [pending, setPending] = useState<TaxRateConfirmKind | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const headingId = useId();

  const rate = state.status === "ready" ? state.details : null;
  const name = rate ? formatPercentage(Number(rate.percentage)) : null;
  useEffect(() => {
    document.title = `${name ?? t("taxRates.details.title")} – KILIAN`;
  }, [name]);

  /** Back to the list; the message is shown there once. */
  const leave = (statusMessage: StatusMessage) => navigate(LIST, { state: { statusMessage } });

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!rate || !name || pending === null) return false;
    const kind = pending;
    const result =
      kind === "delete"
        ? await remove(id, rate.etag)
        : await setActive(id, kind === "reactivate", rate.etag);
    if (result.kind === "failed" || result.kind === "invalid") {
      return true;
    }
    setPending(null);
    if (result.kind === "gone") {
      leave({ tone: "error", text: t("taxRates.gone") });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("taxRates.conflict") });
      refresh();
    } else if (result.kind === "refused") {
      setMessage({
        tone: "error",
        text:
          result.count === 1
            ? t("taxRates.inUse.one")
            : t("taxRates.inUse.other", { count: result.count }),
      });
    } else if (kind === "delete") {
      leave({ tone: "success", text: t("taxRates.deleted", { name }) });
    } else {
      const key = kind === "reactivate" ? "taxRates.reactivated" : "taxRates.deactivated";
      setMessage({ tone: "success", text: t(key, { name }) });
      refresh();
    }
    return false;
  };

  if (state.status !== "ready" || !rate || !name) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("taxRates.details.title")}
        goneText={t("taxRates.details.gone")}
        onRetry={retry}
      />
    );
  }

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <DetailsHeader headingId={headingId} title={name} isActive={rate.isActive}>
        {rate.isActive ? (
          <RowActionButton
            tone="accent"
            icon={<PauseCircleIcon />}
            label={t("taxRates.action.deactivate.label", { name })}
            onClick={() => setPending("deactivate")}
          />
        ) : (
          <RowActionButton
            tone="success"
            icon={<RotateCcwIcon />}
            label={t("taxRates.action.reactivate.label", { name })}
            onClick={() => setPending("reactivate")}
          />
        )}
        <RowActionButton
          tone="danger"
          icon={<TrashIcon />}
          label={t("taxRates.action.delete.label", { name })}
          onClick={() => setPending("delete")}
        />
      </DetailsHeader>
      <StatusAndStamps
        isActive={rate.isActive}
        created={rate.created}
        lastChanged={rate.lastChanged}
      />
      <RelatedLinks
        heading={t("taxRates.related.heading")}
        items={rate.proceedsAccounts.map((account) => ({
          id: account.id,
          to: `/admin/konten/${account.id}`,
          label: formatAccountLabel(Number(account.accountNumber), account.name),
          isActive: account.isActive,
        }))}
      />
      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...taxRateHistoryFormat}
      />
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? confirmTexts(pending, Number(rate.percentage), Number(rate.proceedsAccountCount))
          : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
