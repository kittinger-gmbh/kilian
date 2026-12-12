import { useState } from "react";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import {
  AdminListBody,
  AdminRowActions,
  useListPage,
  useRowConfirm,
} from "../../../components/AdminListPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { ListToolbar } from "../../../components/ListToolbar";
import { TruckIcon } from "../../../components/Icons";
import { StatusBar } from "../../../components/StatusBar";
import { useAdminResource } from "../useAdminResource";
import { VendorFormDialog, type SubmitResult, type VendorInput } from "./VendorFormDialog";
import { vendorActionLabels, vendorOutcomeTexts } from "./confirmTexts";
import { VendorList } from "./VendorList";
import { toSubmitResult, vendorResource } from "./vendorResource";

export default function VendorsPage() {
  const { state, reload, create, get, update, setActive, remove } =
    useAdminResource(vendorResource);
  const [dialog, setDialog] = useState<{ open: boolean; edit?: string }>({ open: false });
  const page = useListPage(state.status === "ready" ? state.items : null);
  const confirm = useRowConfirm(
    page,
    (kind, vendor) =>
      kind === "delete"
        ? remove(vendor.id, vendor.etag)
        : setActive(vendor.id, kind === "reactivate", vendor.etag),
    vendorOutcomeTexts,
  );

  const submit = async (input: VendorInput, etag?: string): Promise<SubmitResult> => {
    if (dialog.edit !== undefined && etag !== undefined) {
      const result = await update(dialog.edit, input, etag);
      if (result.kind === "saved") {
        page.success(t("vendors.saved", { name: input.name.trim() }));
      }
      return toSubmitResult(result);
    }
    const result = await create(input);
    if (result.kind === "saved") {
      page.success(t("vendors.created", { name: result.item?.name ?? input.name.trim() }));
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={page.headingId}>
      <h1 id={page.headingId}>{t("vendors.title")}</h1>
      <ListToolbar
        searchLabel={t("vendors.search.label")}
        searchPlaceholder={t("vendors.search.placeholder")}
        search={page.search}
        onSearchChange={page.setSearch}
        showInactive={page.showInactive}
        onShowInactiveChange={page.setShowInactive}
        addLabel={t("vendors.add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={page.addButton}
      />
      <AdminListBody
        state={state}
        visibleCount={page.visible.length}
        searching={page.term !== ""}
        onRetry={() => void reload()}
        emptyIcon={TruckIcon}
        texts={{
          resultCountOne: t("vendors.resultCount.one"),
          resultCountOther: (count) => t("vendors.resultCount.other", { count }),
          empty: t("vendors.empty"),
          noResults: t("vendors.noResults"),
          onlyInactive: t("vendors.onlyInactive"),
        }}
      >
        <VendorList
          vendors={page.visible}
          renderActions={(vendor) => (
            <AdminRowActions
              isActive={vendor.isActive}
              labels={vendorActionLabels(vendor.name)}
              editRef={page.rowRef(vendor.id)}
              onEdit={() => setDialog({ open: true, edit: vendor.id })}
              onAsk={(kind) => confirm.ask(kind, vendor)}
            />
          )}
        />
      </AdminListBody>
      <ConfirmDialog {...confirm.dialogProps} />
      <VendorFormDialog
        open={dialog.open}
        mode={dialog.edit === undefined ? "add" : "edit"}
        vendorId={dialog.edit}
        onClose={() => setDialog((d) => ({ ...d, open: false }))}
        onSubmit={submit}
        loadVendor={get}
        onGone={() => {
          page.failure(t("vendors.gone"));
          void reload();
        }}
      />
      <StatusBar message={page.message} onDismiss={page.dismissMessage} />
    </section>
  );
}
