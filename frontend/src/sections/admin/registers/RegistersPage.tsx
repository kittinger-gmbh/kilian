import { useState } from "react";
import styles from "../../../components/ListPage.module.css";
import {
  AdminListBody,
  AdminRowActions,
  useListPage,
  useRowConfirm,
} from "../../../components/AdminListPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { CashRegisterIcon } from "../../../components/Icons";
import { ListToolbar } from "../../../components/ListToolbar";
import { StatusBar } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { useSession } from "../../../session/useSession";
import { FiscalConnectionStatus } from "./fiscal/FiscalConnectionStatus";
import { useAdminResource } from "../useAdminResource";
import { registerActionLabels, registerOutcomeTexts } from "./confirmTexts";
import { RegisterFormDialog, type RegisterFormValues } from "./RegisterFormDialog";
import { RegisterList } from "./RegisterList";
import {
  registerResource,
  useRegisterFormLoaders,
  type RegisterWriteResult,
} from "./registerResource";

/**
 * The admin list of registers ("Kassen"): search, the deactivated ones on a switch, the add dialog and the
 * row actions (edit, deactivate or reactivate, delete), each confirmed as on the details page.
 */
export default function RegistersPage() {
  const { state, reload, create, get, update, setActive, remove, resource } =
    useAdminResource(registerResource);
  const { loadLocations, loadAccounts, loadCardTerminals, loadReceiptPrinters, loadRegister } =
    useRegisterFormLoaders(resource.api, get);
  const { hasPermission } = useSession();
  const [dialog, setDialog] = useState<{ open: boolean; editId?: string }>({ open: false });
  const page = useListPage(state.status === "ready" ? state.items : null);
  const confirm = useRowConfirm(
    page,
    (kind, register) =>
      kind === "delete"
        ? remove(register.id, register.etag)
        : setActive(register.id, kind === "reactivate", register.etag),
    registerOutcomeTexts,
    "never",
  );

  const submit = async (
    values: RegisterFormValues,
    id?: string,
    etag?: string,
  ): Promise<RegisterWriteResult> => {
    const result = id === undefined ? await create(values) : await update(id, values, etag ?? "");
    if (result.kind === "saved") {
      page.success(
        id === undefined
          ? t("registers.created", { name: values.name })
          : t("registers.saved", { name: values.name }),
      );
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={page.headingId}>
      <h1 id={page.headingId}>{t("registers.title")}</h1>
      <ListToolbar
        searchLabel={t("registers.search.label")}
        searchPlaceholder={t("registers.search.placeholder")}
        search={page.search}
        onSearchChange={page.setSearch}
        showInactive={page.showInactive}
        onShowInactiveChange={page.setShowInactive}
        addLabel={t("registers.add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={page.addButton}
        extraButtons={hasPermission("fiscal.manage") ? <FiscalConnectionStatus /> : undefined}
      />
      <AdminListBody
        state={state}
        visibleCount={page.visible.length}
        searching={page.term !== ""}
        onRetry={() => void reload()}
        emptyIcon={CashRegisterIcon}
        texts={{
          resultCountOne: t("registers.resultCount.one"),
          resultCountOther: (count) => t("registers.resultCount.other", { count }),
          empty: t("registers.empty"),
          noResults: t("registers.noResults"),
          onlyInactive: t("registers.onlyInactive"),
        }}
      >
        <RegisterList
          registers={page.visible}
          renderActions={(register) => (
            <AdminRowActions
              isActive={register.isActive}
              labels={registerActionLabels(register.name)}
              editRef={page.rowRef(register.id)}
              onEdit={() => setDialog({ open: true, editId: register.id })}
              onAsk={(kind) => confirm.ask(kind, register)}
            />
          )}
        />
      </AdminListBody>
      <ConfirmDialog {...confirm.dialogProps} />
      <RegisterFormDialog
        open={dialog.open}
        mode={dialog.editId === undefined ? "add" : "edit"}
        registerId={dialog.editId}
        onClose={() => setDialog((d) => ({ ...d, open: false }))}
        onSubmit={submit}
        loadLocations={loadLocations}
        loadAccounts={loadAccounts}
        loadCardTerminals={loadCardTerminals}
        loadReceiptPrinters={loadReceiptPrinters}
        loadRegister={loadRegister}
        onGone={() => {
          page.failure(t("registers.gone"));
          void reload();
        }}
      />
      <StatusBar message={page.message} onDismiss={page.dismissMessage} />
    </section>
  );
}
