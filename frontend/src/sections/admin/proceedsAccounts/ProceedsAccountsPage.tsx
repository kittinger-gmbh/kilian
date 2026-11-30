import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import {
  BookIcon,
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  SearchIcon,
  TrashIcon,
} from "../../../components/Icons";
import { ListToolbar } from "../../../components/ListToolbar";
import styles from "../../../components/ListPage.module.css";
import { RowActionButton } from "../../../components/RowActionButton";
import { SegmentedControl } from "../../../components/SegmentedControl";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { formatAccountLabel, type AccountKind } from "./accountNumber";
import { closedTexts, confirmTexts, type ProceedsAccountConfirmKind } from "./confirmTexts";
import {
  ProceedsAccountFormDialog,
  type ProceedsAccountFormValues,
  type ProceedsAccountSubmitResult,
} from "./ProceedsAccountFormDialog";
import { ProceedsAccountList, type ProceedsAccountListItem } from "./ProceedsAccountList";
import { useProceedsAccounts } from "./useProceedsAccounts";
import { ViewState } from "../../../components/ViewState";

const searchable = (account: ProceedsAccountListItem) =>
  `${account.accountNumber} ${account.name}`.toLocaleLowerCase("de");

export default function ProceedsAccountsPage() {
  const { state, reload, create, update, setActive, remove, loadTaxRates, loadAccount } =
    useProceedsAccounts();
  const [dialog, setDialog] = useState<{ open: boolean; edit?: string }>({ open: false });
  const [pending, setPending] = useState<{
    kind: ProceedsAccountConfirmKind;
    account: ProceedsAccountListItem;
  } | null>(null);
  // A message handed over by the details page (after deleting there) is shown once.
  const location = useLocation();
  const navigate = useNavigate();
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  useEffect(() => {
    if ((location.state as { statusMessage?: StatusMessage } | null)?.statusMessage) {
      navigate(location.pathname, { replace: true, state: null });
    }
  }, [location, navigate]);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const success = (text: string) => setMessage({ tone: "success", text });
  const failure = (text: string) => setMessage({ tone: "error", text });
  const headingId = useId();
  const addButton = useRef<HTMLButtonElement>(null);
  const [showInactive, setShowInactive] = useState(false);
  const [search, setSearch] = useState("");
  /** "all" or one kind: asset accounts (2000 to 2999) and proceeds accounts (4000 to 4999). */
  const [kindFilter, setKindFilter] = useState<AccountKind | "all">("all");
  const firstActions = useRef(new Map<string, HTMLButtonElement>());
  // Where focus goes once the list has refreshed after a row disappeared (null = add button).
  const focusTarget = useRef<{ id: string | null } | null>(null);

  // Runs after every render and consumes a pending focus request once the refreshed list is shown.
  useEffect(() => {
    const target = focusTarget.current;
    if (target === null || state.status !== "ready") {
      return;
    }
    focusTarget.current = null;
    const next = target.id === null ? undefined : firstActions.current.get(target.id);
    (next ?? addButton.current)?.focus();
  });

  const term = search.trim().toLocaleLowerCase("de");
  const visible: ProceedsAccountListItem[] =
    state.status === "ready"
      ? state.accounts.filter(
          (a) =>
            (showInactive || a.isActive) &&
            (kindFilter === "all" || a.kind === kindFilter) &&
            (term === "" || searchable(a).includes(term)),
        )
      : [];

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const { kind, account } = pending;
    const name = formatAccountLabel(account.accountNumber, account.name);
    const index = visible.findIndex((a) => a.id === account.id);
    const neighbour = visible[index + 1] ?? visible[index - 1];
    const result =
      kind === "delete"
        ? await remove(account.id, account.etag)
        : await setActive(account.id, kind === "reactivate", account.etag);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      success(
        t(
          `proceedsAccounts.${kind === "delete" ? "deleted" : kind === "reactivate" ? "reactivated" : "deactivated"}`,
          { name },
        ),
      );
      if (kind === "delete" || (kind === "deactivate" && !showInactive)) {
        focusTarget.current = { id: neighbour?.id ?? null };
      }
    } else if (result.kind === "inUse") {
      failure(
        result.count === 1
          ? t("proceedsAccounts.inUse.one")
          : t("proceedsAccounts.inUse.other", { count: result.count }),
      );
    } else if (result.kind === "blocked") {
      // Stays until closed; the link leads to the tax rate that has to be reactivated first.
      setMessage({
        tone: "error",
        text: (
          <>
            {t("proceedsAccounts.reactivationBlocked.before")}
            <Link to={`/admin/steuersaetze/${result.blockedBy.id}`}>{result.blockedBy.label}</Link>
            {t("proceedsAccounts.reactivationBlocked.after")}
          </>
        ),
      });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("proceedsAccounts.conflict") });
    } else {
      failure(t("proceedsAccounts.gone"));
      focusTarget.current = { id: neighbour?.id ?? null };
    }
    setPending(null);
    return false;
  };

  const submit = async (
    values: ProceedsAccountFormValues,
    etag?: string,
  ): Promise<ProceedsAccountSubmitResult> => {
    if (dialog.edit !== undefined && etag !== undefined) {
      const target =
        state.status === "ready" ? state.accounts.find((a) => a.id === dialog.edit) : undefined;
      const result = await update(dialog.edit, { name: values.name }, etag);
      if (result.kind === "saved") {
        success(
          t("proceedsAccounts.saved", {
            name: formatAccountLabel(target?.accountNumber ?? 0, values.name),
          }),
        );
      }
      return result;
    }
    const result = await create({
      accountNumber: values.accountNumber ?? 0,
      name: values.name,
      taxRateId: values.taxRateId,
    });
    if (result.kind === "saved") {
      success(
        t("proceedsAccounts.created", {
          name: formatAccountLabel(values.accountNumber ?? 0, values.name),
        }),
      );
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("proceedsAccounts.title")}</h1>
      <ListToolbar
        searchLabel={t("proceedsAccounts.search.label")}
        searchPlaceholder={t("proceedsAccounts.search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        filters={
          <SegmentedControl<AccountKind | "all">
            label={t("accounts.col.type")}
            value={kindFilter}
            onChange={setKindFilter}
            options={[
              { value: "all", label: t("accounts.filter.all") },
              { value: "asset", label: t("accounts.filter.asset") },
              { value: "proceeds", label: t("accounts.filter.proceeds") },
            ]}
          />
        }
        addLabel={t("proceedsAccounts.add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={addButton}
      />
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? t("proceedsAccounts.resultCount.one")
            : t("proceedsAccounts.resultCount.other", { count: visible.length })
          : ""}
      </div>
      {state.status === "loading" && <ViewState kind="loading" />}
      {state.status === "error" && (
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={() => void reload()}
        />
      )}
      {state.status === "ready" &&
        (state.accounts.length === 0 ? (
          <ViewState kind="empty" icon={BookIcon} text={t("proceedsAccounts.empty")} />
        ) : visible.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={
              term !== "" ? t("proceedsAccounts.noResults") : t("proceedsAccounts.onlyInactive")
            }
          />
        ) : (
          <ProceedsAccountList
            accounts={visible}
            renderActions={(account) => {
              const name = formatAccountLabel(account.accountNumber, account.name);
              const register = (el: HTMLButtonElement | null) => {
                if (el) {
                  firstActions.current.set(account.id, el);
                } else {
                  firstActions.current.delete(account.id);
                }
              };
              return (
                <>
                  <RowActionButton
                    tone="info"
                    icon={<PencilIcon />}
                    label={t("proceedsAccounts.action.edit.label", { name })}
                    buttonRef={register}
                    onClick={() => setDialog({ open: true, edit: account.id })}
                  />
                  {account.isActive ? (
                    <RowActionButton
                      tone="accent"
                      icon={<PauseCircleIcon />}
                      label={t("proceedsAccounts.action.deactivate.label", { name })}
                      onClick={() => setPending({ kind: "deactivate", account })}
                    />
                  ) : (
                    <RowActionButton
                      tone="success"
                      icon={<RotateCcwIcon />}
                      label={t("proceedsAccounts.action.reactivate.label", { name })}
                      onClick={() => setPending({ kind: "reactivate", account })}
                    />
                  )}
                  <RowActionButton
                    tone="danger"
                    icon={<TrashIcon />}
                    label={t("proceedsAccounts.action.delete.label", { name })}
                    onClick={() => setPending({ kind: "delete", account })}
                  />
                </>
              );
            }}
          />
        ))}
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? confirmTexts(
              pending.kind,
              pending.account.accountNumber,
              pending.account.name,
              pending.account.categoryCount,
            )
          : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <ProceedsAccountFormDialog
        open={dialog.open}
        mode={dialog.edit !== undefined ? "edit" : "add"}
        accountId={dialog.edit}
        onClose={() => setDialog({ open: false })}
        onSubmit={submit}
        loadTaxRates={loadTaxRates}
        loadAccount={loadAccount}
        onGone={() => {
          failure(t("proceedsAccounts.gone"));
          void reload();
        }}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
