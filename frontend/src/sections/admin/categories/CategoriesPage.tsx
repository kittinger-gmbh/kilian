import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { Link } from "react-router";
import {
  AdminListBody,
  useHandedOverMessage,
  useRowConfirm,
} from "../../../components/AdminListPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import {
  CollapseAllIcon,
  ExpandAllIcon,
  FolderPlusIcon,
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  TagIcon,
  TrashIcon,
} from "../../../components/Icons";
import styles from "../../../components/ListPage.module.css";
import { ListToolbar } from "../../../components/ListToolbar";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { useAdminResource } from "../useAdminResource";
import { buildTree, type CategoryListItem } from "./buildTree";
import { CategoryFormDialog, type CategoryFormValues } from "./CategoryFormDialog";
import { categoryActionLabels, categoryOutcomeTexts } from "./confirmTexts";
import { CategoryTree } from "./CategoryTree";
import {
  categoryResource,
  createCategory,
  forDelete,
  forStatusChange,
  toSubmitResult,
  useCategoryFormLoaders,
} from "./categoryResource";

type DialogState = { open: false } | { open: true; edit: string } | { open: true; parent?: string };

export default function CategoriesPage() {
  const { state, reload, refresh, get, update, setActive, remove, resource } =
    useAdminResource(categoryResource);
  const { loadAccounts, loadCategory, hasActiveAccount } = useCategoryFormLoaders(
    resource.api,
    get,
    true,
  );
  const [dialog, setDialog] = useState<DialogState>({ open: false });
  // A message handed over by the details page (after deleting there) is shown once.
  const { message, setMessage, dismissMessage } = useHandedOverMessage();
  const success = (text: ReactNode) => setMessage({ tone: "success", text });
  const failure = (text: ReactNode) => setMessage({ tone: "error", text });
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

  const categories = useMemo(() => (state.status === "ready" ? state.items : []), [state]);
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

  /** After the refresh focus moves to the row below the removed one (as shown), else the one above, else the add button. */
  const focusNeighbourOf = (id: string) => {
    const flat = groups.flatMap((g) => [g.category, ...(g.expanded ? g.children : [])]);
    const index = flat.findIndex((c) => c.id === id);
    const neighbour = flat[index + 1] ?? flat[index - 1];
    focusTarget.current = { id: neighbour?.id ?? null };
  };

  const confirm = useRowConfirm(
    { setMessage, success, failure, showInactive, focusNeighbourOf },
    async (kind, category) =>
      kind === "delete"
        ? forDelete(await remove(category.id, category.etag))
        : forStatusChange(await setActive(category.id, kind === "reactivate", category.etag)),
    categoryOutcomeTexts<CategoryListItem>(
      categories,
      (category) => category,
      () => [],
    ),
    "always",
  );

  const submit = async (values: CategoryFormValues, etag?: string) => {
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
      return toSubmitResult(result);
    }
    const result = await createCategory(resource.api, refresh, values);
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
      <AdminListBody
        state={state}
        visibleCount={rowCount}
        searching={term !== ""}
        onRetry={() => void reload()}
        emptyIcon={TagIcon}
        texts={{
          resultCountOne: t("categories.resultCount.one"),
          resultCountOther: (count) => t("categories.resultCount.other", { count }),
          empty: t("categories.empty"),
          noResults: t("categories.noResults"),
          onlyInactive: t("categories.onlyInactive"),
        }}
      >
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
            const labels = categoryActionLabels(category.displayName);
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
                  label={labels.edit}
                  buttonRef={register}
                  onClick={() => setDialog({ open: true, edit: category.id })}
                />
                {category.isBuiltIn ? null : category.isActive ? (
                  <RowActionButton
                    tone="accent"
                    icon={<PauseCircleIcon />}
                    label={labels.deactivate}
                    onClick={() => confirm.ask("deactivate", category)}
                  />
                ) : (
                  <RowActionButton
                    tone="success"
                    icon={<RotateCcwIcon />}
                    label={labels.reactivate}
                    onClick={() => confirm.ask("reactivate", category)}
                  />
                )}
                {!category.isBuiltIn && (
                  <RowActionButton
                    tone="danger"
                    icon={<TrashIcon />}
                    label={labels.delete}
                    onClick={() => confirm.ask("delete", category)}
                  />
                )}
              </>
            );
          }}
        />
      </AdminListBody>
      <ConfirmDialog {...confirm.dialogProps} />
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
