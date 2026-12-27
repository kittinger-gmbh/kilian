import { useMemo, useState } from "react";
import {
  AdminListBody,
  AdminRowActions,
  useListPage,
  useRowConfirm,
} from "../../../components/AdminListPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { BookIcon } from "../../../components/Icons";
import { ListToolbar } from "../../../components/ListToolbar";
import styles from "../../../components/ListPage.module.css";
import { SegmentedControl } from "../../../components/SegmentedControl";
import { StatusBar } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { requireBlocker, useAdminResource } from "../useAdminResource";
import { formatAccountLabel, type AccountKind } from "./accountNumber";
import { proceedsAccountActionLabels, proceedsAccountOutcomeTexts } from "./confirmTexts";
import {
  ProceedsAccountFormDialog,
  type ProceedsAccountFormValues,
  type ProceedsAccountSubmitResult,
} from "./ProceedsAccountFormDialog";
import { ProceedsAccountList, type ProceedsAccountListItem } from "./ProceedsAccountList";
import {
  byAccountNumber,
  proceedsAccountResource,
  toSubmitResult,
  useProceedsAccountFormLoaders,
} from "./proceedsAccountResource";

const matches = (account: ProceedsAccountListItem, term: string) =>
  `${account.accountNumber} ${account.name}`.toLocaleLowerCase("de").includes(term);

export default function ProceedsAccountsPage() {
  const { state, reload, create, get, update, setActive, remove, resource } =
    useAdminResource(proceedsAccountResource);
  const { loadTaxRates, loadAccount } = useProceedsAccountFormLoaders(resource.api, get);
  const [dialog, setDialog] = useState<{ open: boolean; edit?: string }>({ open: false });
  /** "all" or one kind: asset (2000 to 2999), clearing (3000 to 3999) or proceeds accounts (4000 to 4999). */
  const [kindFilter, setKindFilter] = useState<AccountKind | "all">("all");
  const items = useMemo(
    () =>
      state.status === "ready"
        ? byAccountNumber(state.items).filter((a) => kindFilter === "all" || a.kind === kindFilter)
        : null,
    [state, kindFilter],
  );
  const page = useListPage(items, matches);
  const confirm = useRowConfirm<ProceedsAccountListItem>(
    page,
    async (kind, account) =>
      requireBlocker(
        kind === "delete"
          ? await remove(account.id, account.etag)
          : await setActive(account.id, kind === "reactivate", account.etag),
      ),
    proceedsAccountOutcomeTexts,
    "always",
  );

  const submit = async (
    values: ProceedsAccountFormValues,
    etag?: string,
  ): Promise<ProceedsAccountSubmitResult> => {
    if (dialog.edit !== undefined && etag !== undefined) {
      const target =
        state.status === "ready" ? state.items.find((a) => a.id === dialog.edit) : undefined;
      const result = await update(dialog.edit, { name: values.name }, etag);
      if (result.kind === "saved") {
        page.success(
          t("proceedsAccounts.saved", {
            name: formatAccountLabel(target?.accountNumber ?? 0, values.name),
          }),
        );
      }
      return toSubmitResult(result);
    }
    const result = await create({
      accountNumber: values.accountNumber ?? 0,
      name: values.name,
      taxRateId: values.taxRateId,
    });
    if (result.kind === "saved") {
      page.success(
        t("proceedsAccounts.created", {
          name: formatAccountLabel(values.accountNumber ?? 0, values.name),
        }),
      );
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={page.headingId}>
      <h1 id={page.headingId}>{t("proceedsAccounts.title")}</h1>
      <ListToolbar
        searchLabel={t("proceedsAccounts.search.label")}
        searchPlaceholder={t("proceedsAccounts.search.placeholder")}
        search={page.search}
        onSearchChange={page.setSearch}
        showInactive={page.showInactive}
        onShowInactiveChange={page.setShowInactive}
        filters={
          <SegmentedControl<AccountKind | "all">
            label={t("accounts.col.type")}
            value={kindFilter}
            onChange={setKindFilter}
            options={[
              { value: "all", label: t("accounts.filter.all") },
              { value: "asset", label: t("accounts.filter.asset") },
              { value: "clearing", label: t("accounts.filter.clearing") },
              { value: "proceeds", label: t("accounts.filter.proceeds") },
            ]}
          />
        }
        addLabel={t("proceedsAccounts.add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={page.addButton}
      />
      <AdminListBody
        state={state}
        visibleCount={page.visible.length}
        searching={page.term !== ""}
        onRetry={() => void reload()}
        emptyIcon={BookIcon}
        texts={{
          resultCountOne: t("proceedsAccounts.resultCount.one"),
          resultCountOther: (count) => t("proceedsAccounts.resultCount.other", { count }),
          empty: t("proceedsAccounts.empty"),
          noResults: t("proceedsAccounts.noResults"),
          onlyInactive: t("proceedsAccounts.onlyInactive"),
        }}
      >
        <ProceedsAccountList
          accounts={page.visible}
          renderActions={(account) => (
            <AdminRowActions
              isActive={account.isActive}
              labels={proceedsAccountActionLabels(account)}
              editRef={page.rowRef(account.id)}
              onEdit={() => setDialog({ open: true, edit: account.id })}
              onAsk={(kind) => confirm.ask(kind, account)}
            />
          )}
        />
      </AdminListBody>
      <ConfirmDialog {...confirm.dialogProps} />
      <ProceedsAccountFormDialog
        open={dialog.open}
        mode={dialog.edit !== undefined ? "edit" : "add"}
        accountId={dialog.edit}
        onClose={() => setDialog({ open: false })}
        onSubmit={submit}
        loadTaxRates={loadTaxRates}
        loadAccount={loadAccount}
        onGone={() => {
          page.failure(t("proceedsAccounts.gone"));
          void reload();
        }}
      />
      <StatusBar message={page.message} onDismiss={page.dismissMessage} />
    </section>
  );
}
