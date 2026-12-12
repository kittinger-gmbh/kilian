import { useState } from "react";
import { useParams } from "react-router";
import { t } from "../../../i18n/de";
import { AdminRowActions } from "../../../components/AdminListPage";
import {
  AdminDetailsPage,
  useAdminDetails,
  useDetailsConfirm,
} from "../../../components/AdminDetailsPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { DetailsHeader, Fields, Stamps } from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { StatusBar } from "../../../components/StatusBar";
import { useAdminResourceApi } from "../useAdminResource";
import { vendorActionLabels, vendorOutcomeTexts } from "./confirmTexts";
import { VendorFormDialog, type SubmitResult, type VendorInput } from "./VendorFormDialog";
import { vendorHistoryFormat } from "./vendorHistory";
import { toSubmitResult, vendorResource } from "./vendorResource";
import { formatCalculationFactor } from "./calculationFactor";

const LIST_PATH = "/admin/lieferanten";

/** Read-only details of one vendor (`/admin/lieferanten/:id`) with the full history below. */
export default function VendorDetailsPage() {
  const { id = "" } = useParams();
  const { get, update, setActive, remove, history } = useAdminResourceApi(vendorResource);
  const page = useAdminDetails(get, id, LIST_PATH, (details) => details.vendor.name);
  const [editing, setEditing] = useState(false);
  const loaded = page.state.status === "ready" ? page.state.details : null;
  const dialogProps = useDetailsConfirm(
    page,
    loaded?.vendor ?? null,
    (kind) =>
      kind === "delete"
        ? remove(id, loaded?.etag ?? "")
        : setActive(id, kind === "reactivate", loaded?.etag ?? ""),
    vendorOutcomeTexts,
  );

  const submit = async (input: VendorInput, etag?: string): Promise<SubmitResult> => {
    const result = await update(id, input, etag ?? "");
    if (result.kind === "saved") {
      page.setMessage({ tone: "success", text: t("vendors.saved", { name: input.name.trim() }) });
      page.refresh();
    }
    return toSubmitResult(result);
  };

  return (
    <AdminDetailsPage
      state={page.state}
      listPath={LIST_PATH}
      title={t("vendors.details.title")}
      goneText={t("vendors.details.gone")}
      onRetry={page.retry}
      headingId={page.headingId}
    >
      {({ vendor, created, lastChanged }) => (
        <>
          <DetailsHeader headingId={page.headingId} title={vendor.name} isActive={vendor.isActive}>
            <AdminRowActions
              isActive={vendor.isActive}
              labels={vendorActionLabels(vendor.name)}
              onEdit={() => setEditing(true)}
              onAsk={page.setPending}
            />
          </DetailsHeader>
          <Fields
            items={[
              [t("vendors.column.factor"), formatCalculationFactor(vendor.calculationFactor)],
              [
                t("vendors.column.activeArticles"),
                vendor.activeArticleCount.toLocaleString("de-DE"),
              ],
              [
                t("vendors.details.status"),
                t(vendor.isActive ? "vendors.status.active" : "vendors.status.inactive"),
              ],
            ]}
          />
          <Stamps created={created} lastChanged={lastChanged} />
          <HistorySection
            loadHistory={() => history(id)}
            refreshKey={`${id}:${page.version}`}
            {...vendorHistoryFormat}
          />
          <ConfirmDialog {...dialogProps} />
          <VendorFormDialog
            open={editing}
            mode="edit"
            vendorId={id}
            onClose={() => setEditing(false)}
            onSubmit={submit}
            loadVendor={get}
            onGone={() => page.leave({ tone: "error", text: t("vendors.gone") })}
          />
          <StatusBar message={page.message} onDismiss={() => page.setMessage(null)} />
        </>
      )}
    </AdminDetailsPage>
  );
}
