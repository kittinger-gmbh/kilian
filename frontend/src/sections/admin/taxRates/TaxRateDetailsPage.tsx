import { useParams } from "react-router";
import { AdminDetailsPage, useAdminDetails } from "../../../components/AdminDetailsPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { DetailsHeader, StatusAndStamps } from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { PauseCircleIcon, RotateCcwIcon, TrashIcon } from "../../../components/Icons";
import { RelatedLinks } from "../../../components/RelatedLinks";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { useAdminResourceApi } from "../useAdminResource";
import { closedTexts, confirmTexts, type TaxRateConfirmKind } from "./confirmTexts";
import { formatPercentage } from "./formatPercentage";
import { taxRateHistoryFormat } from "./taxRateHistory";
import { taxRateResource } from "./taxRateResource";

const LIST_PATH = "/admin/steuersaetze";

/** Read-only details of one tax rate (`/admin/steuersaetze/:id`) with its accounts and history. */
export default function TaxRateDetailsPage() {
  const { id = "" } = useParams();
  const { get, history, setActive, remove } = useAdminResourceApi(taxRateResource);
  const page = useAdminDetails(get, id, LIST_PATH, (rate) =>
    formatPercentage(Number(rate.percentage)),
  );
  const rate = page.state.status === "ready" ? page.state.details : null;
  const pending: TaxRateConfirmKind | null = page.pending;

  /**
   * Runs after the user confirmed; resolves `true` when the dialog must stay open (failure). The confirmation text
   * names the accounts that keep a deactivated rate, which the shared confirmation does not take, so it stays here.
   */
  const confirmPending = async (): Promise<boolean> => {
    if (!rate || pending === null) return false;
    const name = formatPercentage(Number(rate.percentage));
    const result =
      pending === "delete"
        ? await remove(id, rate.etag)
        : await setActive(id, pending === "reactivate", rate.etag);
    if (result.kind === "failed" || result.kind === "invalid") {
      return true;
    }
    page.setPending(null);
    if (result.kind === "gone") {
      page.leave({ tone: "error", text: t("taxRates.gone") });
    } else if (result.kind === "conflict") {
      page.setMessage({ tone: "warning", text: t("taxRates.conflict") });
      page.refresh();
    } else if (result.kind === "refused") {
      page.setMessage({
        tone: "error",
        text:
          result.count === 1
            ? t("taxRates.inUse.one")
            : t("taxRates.inUse.other", { count: result.count }),
      });
    } else if (pending === "delete") {
      page.leave({ tone: "success", text: t("taxRates.deleted", { name }) });
    } else {
      const key = pending === "reactivate" ? "taxRates.reactivated" : "taxRates.deactivated";
      page.setMessage({ tone: "success", text: t(key, { name }) });
      page.refresh();
    }
    return false;
  };

  return (
    <AdminDetailsPage
      state={page.state}
      listPath={LIST_PATH}
      title={t("taxRates.details.title")}
      goneText={t("taxRates.details.gone")}
      onRetry={page.retry}
      headingId={page.headingId}
    >
      {(rateDetails) => {
        const name = formatPercentage(Number(rateDetails.percentage));
        return (
          <>
            <DetailsHeader headingId={page.headingId} title={name} isActive={rateDetails.isActive}>
              {rateDetails.isActive ? (
                <RowActionButton
                  tone="accent"
                  icon={<PauseCircleIcon />}
                  label={t("taxRates.action.deactivate.label", { name })}
                  onClick={() => page.setPending("deactivate")}
                />
              ) : (
                <RowActionButton
                  tone="success"
                  icon={<RotateCcwIcon />}
                  label={t("taxRates.action.reactivate.label", { name })}
                  onClick={() => page.setPending("reactivate")}
                />
              )}
              <RowActionButton
                tone="danger"
                icon={<TrashIcon />}
                label={t("taxRates.action.delete.label", { name })}
                onClick={() => page.setPending("delete")}
              />
            </DetailsHeader>
            <StatusAndStamps
              isActive={rateDetails.isActive}
              created={rateDetails.created}
              lastChanged={rateDetails.lastChanged}
            />
            <RelatedLinks
              heading={t("taxRates.related.heading")}
              items={rateDetails.proceedsAccounts.map((account) => ({
                id: account.id,
                to: `/admin/konten/${account.id}`,
                label: formatAccountLabel(Number(account.accountNumber), account.name),
                isActive: account.isActive,
              }))}
            />
            <HistorySection
              loadHistory={() => history(id)}
              refreshKey={`${id}:${page.version}`}
              {...taxRateHistoryFormat}
            />
            <ConfirmDialog
              open={pending !== null}
              {...(pending
                ? confirmTexts(
                    pending,
                    Number(rateDetails.percentage),
                    Number(rateDetails.proceedsAccountCount),
                  )
                : closedTexts)}
              onCancel={() => page.setPending(null)}
              onConfirm={confirmPending}
            />
            <StatusBar message={page.message} onDismiss={() => page.setMessage(null)} />
          </>
        );
      }}
    </AdminDetailsPage>
  );
}
