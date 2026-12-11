import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import {
  CollapseAllIcon,
  ExpandAllIcon,
  FolderPlusIcon,
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  SearchIcon,
  TagIcon,
  TrashIcon,
} from "../../../components/Icons";
import styles from "../../../components/ListPage.module.css";
import { ListToolbar } from "../../../components/ListToolbar";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { buildTree, type CategoryListItem } from "./buildTree";
import {
  CategoryFormDialog,
  type CategoryFormValues,
  type CategorySubmitResult,
} from "./CategoryFormDialog";
import { successText } from "./cascade";
import { CategoryStatusDialog, type PendingStatus } from "./CategoryStatusDialog";
import { CategoryTree } from "./CategoryTree";
import { useCategories } from "./useCategories";
import { ViewState } from "../../../components/ViewState";

type DialogState = { open: false } | { open: true; edit: string } | { open: true; parent?: string };

export default function CategoriesPage() {
  const {
    state,
    reload,
    create,
    update,
    setActive,
    remove,
    loadAccounts,
    loadCategory,
    hasActiveAccount,
  } = useCategories();
  const [dialog, setDialog] = useState<DialogState>({ open: false });
  const [pending, setPending] = useState<CategoryListItem | null>(null);
  const [pendingStatus, setPendingStatus] = useState<PendingStatus | null>(null);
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
  // Component state only: every visit starts with all parents expanded (FR-023).
  const [collapsed, setCollapsed] = useState<ReadonlySet<string>>(() => new Set());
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

  const categories = useMemo(() => (state.status === "ready" ? state.categories : []), [state]);
  const groups = useMemo(
    () => buildTree(categories, { showInactive, search, collapsed }),
    [categories, showInactive, search, collapsed],
  );
  const term = search.trim();
  const rowCount = groups.reduce((count, g) => count + 1 + (g.expanded ? g.children.length : 0), 0);
  const noAccount = hasActiveAccount === false;
  const parentsWithChildren = groups.filter((g) => g.children.length > 0).map((g) => g.category.id);

  const toggle = (id: string) =>
    setCollapsed((current) => {
      const next = new Set(current);
      if (!next.delete(id)) {
        next.add(id);
      }
      return next;
    });
  const collapseAll = () =>
    setCollapsed((current) => new Set([...current, ...parentsWithChildren]));
  const expandAll = () =>
    setCollapsed(
      (current) => new Set([...current].filter((id) => !parentsWithChildren.includes(id))),
    );

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmDelete = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const target = pending;
    const flat = groups.flatMap((g) => [g.category, ...(g.expanded ? g.children : [])]);
    const index = flat.findIndex((c) => c.id === target.id);
    const neighbour = flat[index + 1] ?? flat[index - 1];
    const result = await remove(target.id, target.etag);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      success(t("categories.deleted", { name: target.displayName }));
      focusTarget.current = { id: neighbour?.id ?? null };
    } else if (result.kind === "inUse") {
      failure(
        result.count === 1
          ? t("categories.inUse.one")
          : t("categories.inUse.other", { count: result.count }),
      );
    } else if (result.kind === "hasArticles") {
      failure(
        t("categories.hasArticles.delete", { name: target.displayName, count: result.count }),
      );
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("categories.conflict") });
    } else {
      failure(t("categories.gone"));
      focusTarget.current = { id: neighbour?.id ?? null };
    }
    setPending(null);
    return false;
  };

  /** Runs after the user confirmed a status change; resolves `true` when the dialog must stay open. */
  const confirmStatus = async (): Promise<boolean> => {
    if (!pendingStatus) {
      return false;
    }
    const { kind, category: target } = pendingStatus;
    const flat = groups.flatMap((g) => [g.category, ...(g.expanded ? g.children : [])]);
    const index = flat.findIndex((c) => c.id === target.id);
    const neighbour = flat[index + 1] ?? flat[index - 1];
    const result = await setActive(target.id, kind === "reactivate", target.etag);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      success(successText(kind, result.changed));
      if (kind === "deactivate" && !showInactive) {
        focusTarget.current = { id: neighbour?.id ?? null };
      }
    } else if (result.kind === "blocked") {
      // Stays until closed; the link leads to the account that has to be reactivated first.
      setMessage({
        tone: "error",
        text: (
          <>
            {t("categories.reactivationBlocked.before")}
            <Link to={`/admin/konten/${result.blockedBy.id}`}>{result.blockedBy.label}</Link>
            {t("categories.reactivationBlocked.after")}
          </>
        ),
      });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("categories.conflict") });
    } else {
      failure(t("categories.gone"));
      focusTarget.current = { id: neighbour?.id ?? null };
    }
    setPendingStatus(null);
    return false;
  };

  const submit = async (
    values: CategoryFormValues,
    etag?: string,
  ): Promise<CategorySubmitResult> => {
    if ("edit" in dialog && etag !== undefined) {
      const target = categories.find((c) => c.id === dialog.edit);
      const result = await update(
        dialog.edit,
        {
          name: values.name,
          proceedsAccountId: values.proceedsAccountId,
          noCustomerDiscount: values.noCustomerDiscount,
        },
        etag,
      );
      if (result.kind === "saved") {
        const parentName = target?.parentId
          ? categories.find((c) => c.id === target.parentId)?.name
          : undefined;
        success(
          t("categories.saved", {
            name: parentName ? `${parentName} | ${values.name}` : values.name,
          }),
        );
      }
      return result;
    }
    const result = await create(values);
    if (result.kind === "saved") {
      const parentName = values.parentId
        ? categories.find((c) => c.id === values.parentId)?.name
        : undefined;
      success(
        t("categories.created", {
          name: parentName ? `${parentName} | ${values.name}` : values.name,
        }),
      );
    } else if (result.kind === "hasArticles") {
      const parentName = categories.find((c) => c.id === values.parentId)?.name ?? "";
      failure(t("categories.hasArticles.addSub", { name: parentName, count: result.count }));
    }
    return result;
  };

  const parent =
    dialog.open && "parent" in dialog && dialog.parent !== undefined
      ? categories.find((c) => c.id === dialog.parent)
      : undefined;

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("categories.title")}</h1>
      <ListToolbar
        searchLabel={t("categories.search.label")}
        searchPlaceholder={t("categories.search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        addLabel={t("categories.add")}
        addDisabled={noAccount}
        addDisabledReason={t("categories.needAccount")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={addButton}
        extraButtons={
          <>
            <RowActionButton
              tone="neutral"
              icon={<CollapseAllIcon />}
              label={t("categories.collapseAll")}
              onClick={collapseAll}
            />
            <RowActionButton
              tone="neutral"
              icon={<ExpandAllIcon />}
              label={t("categories.expandAll")}
              onClick={expandAll}
            />
          </>
        }
      />
      {noAccount && (
        <p className={styles.hint}>
          {t("categories.needAccount")} <Link to="/admin/konten">{t("categories.toAccounts")}</Link>
        </p>
      )}
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && rowCount > 0
          ? rowCount === 1
            ? t("categories.resultCount.one")
            : t("categories.resultCount.other", { count: rowCount })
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
        (categories.length === 0 ? (
          <ViewState kind="empty" icon={TagIcon} text={t("categories.empty")} />
        ) : groups.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={term !== "" ? t("categories.noResults") : t("categories.onlyInactive")}
          />
        ) : (
          <CategoryTree
            groups={groups}
            onToggle={toggle}
            renderActions={(category, isTopLevel) => {
              const register = (el: HTMLButtonElement | null) => {
                if (el) {
                  firstActions.current.set(category.id, el);
                } else {
                  firstActions.current.delete(category.id);
                }
              };
              return (
                <>
                  {isTopLevel && (
                    <RowActionButton
                      tone="success"
                      icon={<FolderPlusIcon />}
                      label={t("categories.action.addSub.label", { name: category.displayName })}
                      disabled={!category.isActive}
                      disabledReason={t("categories.action.addSub.disabled", {
                        name: category.displayName,
                      })}
                      onClick={() => setDialog({ open: true, parent: category.id })}
                    />
                  )}
                  <RowActionButton
                    tone="info"
                    icon={<PencilIcon />}
                    label={t("categories.action.edit.label", { name: category.displayName })}
                    buttonRef={register}
                    onClick={() => setDialog({ open: true, edit: category.id })}
                  />
                  {category.isActive ? (
                    <RowActionButton
                      tone="accent"
                      icon={<PauseCircleIcon />}
                      label={t("categories.action.deactivate.label", {
                        name: category.displayName,
                      })}
                      onClick={() => setPendingStatus({ kind: "deactivate", category })}
                    />
                  ) : (
                    <RowActionButton
                      tone="success"
                      icon={<RotateCcwIcon />}
                      label={t("categories.action.reactivate.label", {
                        name: category.displayName,
                      })}
                      onClick={() => setPendingStatus({ kind: "reactivate", category })}
                    />
                  )}
                  <RowActionButton
                    tone="danger"
                    icon={<TrashIcon />}
                    label={t("categories.action.delete.label", { name: category.displayName })}
                    onClick={() => setPending(category)}
                  />
                </>
              );
            }}
          />
        ))}
      <ConfirmDialog
        open={pending !== null}
        title={pending ? t("categories.delete.title") : ""}
        body={pending ? t("categories.delete.body", { name: pending.displayName }) : ""}
        confirmLabel={pending ? t("categories.delete.confirm") : ""}
        tone="danger"
        onCancel={() => setPending(null)}
        onConfirm={confirmDelete}
      />
      <CategoryStatusDialog
        pending={pendingStatus}
        categories={categories}
        onCancel={() => setPendingStatus(null)}
        onConfirm={confirmStatus}
      />
      <CategoryFormDialog
        open={dialog.open}
        mode={"edit" in dialog ? "edit" : "add"}
        categoryId={"edit" in dialog ? dialog.edit : undefined}
        parent={parent}
        onClose={() => setDialog({ open: false })}
        onSubmit={submit}
        loadAccounts={loadAccounts}
        loadCategory={loadCategory}
        onGone={() => {
          failure(t("categories.gone"));
          void reload();
        }}
        onParentUnavailable={() => void reload()}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
