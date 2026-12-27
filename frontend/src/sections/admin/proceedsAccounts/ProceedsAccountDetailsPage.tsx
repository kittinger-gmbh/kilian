import { useState } from "react";
import { Link, useParams } from "react-router";
import { AdminRowActions } from "../../../components/AdminListPage";
import {
  AdminDetailsPage,
  useAdminDetails,
  useDetailsConfirm,
} from "../../../components/AdminDetailsPage";
import { Badge } from "../../../components/Badge";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { DetailsHeader, StatusAndStamps } from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { RelatedLinks } from "../../../components/RelatedLinks";
import { StatusBar } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { formatPercentage } from "../taxRates/formatPercentage";
import { requireBlocker, useAdminResourceApi } from "../useAdminResource";
import { formatAccountLabel, kindLabel } from "./accountNumber";
import { proceedsAccountActionLabels, proceedsAccountOutcomeTexts } from "./confirmTexts";
import {
  ProceedsAccountFormDialog,
  type ProceedsAccountFormValues,
  type ProceedsAccountSubmitResult,
} from "./ProceedsAccountFormDialog";
import { proceedsAccountHistoryFormat } from "./proceedsAccountHistory";
import {
  proceedsAccountResource,
  toSubmitResult,
  useProceedsAccountFormLoaders,
} from "./proceedsAccountResource";

const LIST_PATH = "/admin/konten";
const noRates = async () => [];

const labelOf = (account: { accountNumber: number | string; name: string }) =>
  formatAccountLabel(Number(account.accountNumber), account.name);

/** Details of one account (`/admin/konten/:id`) with its categories and history. */
export default function ProceedsAccountDetailsPage() {
  const { id = "" } = useParams();
  const { api, get, update, setActive, remove, history } =
    useAdminResourceApi(proceedsAccountResource);
  const { loadAccount } = useProceedsAccountFormLoaders(api, get);
  const page = useAdminDetails(get, id, LIST_PATH, labelOf, t("proceedsAccounts.details.title"));
  const [editing, setEditing] = useState(false);
  const account = page.state.status === "ready" ? page.state.details : null;
  const dialogProps = useDetailsConfirm(
    page,
    account,
    async (kind) =>
      requireBlocker(
        kind === "delete"
          ? await remove(id, account?.etag ?? "")
          : await setActive(id, kind === "reactivate", account?.etag ?? ""),
      ),
    proceedsAccountOutcomeTexts,
  );

  const submit = async (
    values: ProceedsAccountFormValues,
    etag?: string,
  ): Promise<ProceedsAccountSubmitResult> => {
    const result = await update(id, { name: values.name }, etag ?? "");
    if (result.kind === "saved") {
      page.setMessage({
        tone: "success",
        text: t("proceedsAccounts.saved", {
          name: formatAccountLabel(Number(account?.accountNumber ?? 0), values.name.trim()),
        }),
      });
      page.refresh();
    }
    return toSubmitResult(result);
  };

  return (
    <AdminDetailsPage
      state={page.state}
      listPath={LIST_PATH}
      title={t("proceedsAccounts.details.title")}
      goneText={t("proceedsAccounts.details.gone")}
      onRetry={page.retry}
      headingId={page.headingId}
    >
      {(details) => {
        const rate = details.taxRate;
        return (
          <>
            <DetailsHeader
              headingId={page.headingId}
              title={labelOf(details)}
              isActive={details.isActive}
            >
              <AdminRowActions
                isActive={details.isActive}
                labels={proceedsAccountActionLabels(details)}
                onEdit={() => setEditing(true)}
                onAsk={page.setPending}
              />
            </DetailsHeader>
            <StatusAndStamps
              isActive={details.isActive}
              extra={[
                [t("accounts.col.type"), kindLabel(details.kind)],
                // A Verrechnungskonto has no tax rate, so it has no row for one (feature 017).
                ...(details.kind === "clearing"
                  ? []
                  : [
                      [
                        t("proceedsAccounts.column.taxRate"),
                        rate ? (
                          <>
                            <Link to={`/admin/steuersaetze/${rate.id}`}>
                              {formatPercentage(Number(rate.percentage))}
                            </Link>
                            {!rate.isActive && (
                              <>
                                {" "}
                                <Badge>{t("common.status.inactive")}</Badge>
                              </>
                            )}
                          </>
                        ) : (
                          "–"
                        ),
                      ] as const,
                    ]),
              ]}
              created={details.created}
              lastChanged={details.lastChanged}
            />
            <RelatedLinks
              heading={t("proceedsAccounts.related.heading")}
              items={details.categories.map((category) => ({
                id: category.id,
                to: `/admin/kategorien/${category.id}`,
                label: category.displayName,
                isActive: category.isActive,
              }))}
            />
            <HistorySection
              loadHistory={() => history(id)}
              refreshKey={`${id}:${page.version}`}
              {...proceedsAccountHistoryFormat}
            />
            <ConfirmDialog {...dialogProps} />
            <ProceedsAccountFormDialog
              open={editing}
              mode="edit"
              accountId={id}
              onClose={() => setEditing(false)}
              onSubmit={submit}
              loadTaxRates={noRates}
              loadAccount={loadAccount}
              onGone={() => page.leave({ tone: "error", text: t("proceedsAccounts.gone") })}
            />
            <StatusBar message={page.message} onDismiss={() => page.setMessage(null)} />
          </>
        );
      }}
    </AdminDetailsPage>
  );
}
