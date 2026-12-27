import { useCallback, useEffect, useMemo, useState, type ReactNode } from "react";
import { Link, useParams } from "react-router";
import { AdminRowActions } from "../../../components/AdminListPage";
import { FolderPlusIcon, PencilIcon } from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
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
import { useAdminResourceApi } from "../useAdminResource";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import type { CategoryListItem } from "./buildTree";
import { categoryHistoryFormat } from "./categoryHistory";
import {
  categoryResource,
  createCategory,
  forDelete,
  forStatusChange,
  toListItem,
  toSubmitResult,
  useCategoryFormLoaders,
  type CategoryDetailsDto as Dto,
} from "./categoryResource";
import { CategoryFormDialog, type CategoryFormValues } from "./CategoryFormDialog";
import { categoryActionLabels, categoryOutcomeTexts } from "./confirmTexts";

const LIST_PATH = "/admin/kategorien";

/**
 * The family around the category as a list for the cascade texts: the category itself, its parent
 * and its subcategories (names are the part after "Parent | " of the display name).
 */
function familyOf(dto: Dto): CategoryListItem[] {
  const self = toListItem(dto);
  const related = (
    ref: { id: string; displayName: string; isActive: boolean },
    parentId: string | null,
  ) => ({
    ...self,
    id: ref.id,
    name: ref.displayName.split(" | ").pop() ?? ref.displayName,
    displayName: ref.displayName,
    parentId,
    isActive: ref.isActive,
  });
  return [
    self,
    ...(dto.parent ? [related(dto.parent, null)] : []),
    ...dto.subcategories.map((sub) => related(sub, dto.id)),
  ];
}

/** Read-only details of one category (`/admin/kategorien/:id`) with its family and history. */
export default function CategoryDetailsPage() {
  const { id = "" } = useParams();
  const { api, get, update, setActive, remove, history } = useAdminResourceApi(categoryResource);
  const refreshNothing = useCallback(async () => {}, []);
  const { loadAccounts, loadCategory } = useCategoryFormLoaders(api, get, false);
  const page = useAdminDetails(
    get,
    id,
    LIST_PATH,
    (details) => details.displayName,
    t("categories.details.title"),
  );
  const [editing, setEditing] = useState(false);
  // Only "Kommissionsware" adds subcategories from its details page (feature 017).
  const [adding, setAdding] = useState(false);
  const category = page.state.status === "ready" ? page.state.details : null;
  const family = useMemo(() => (category ? familyOf(category) : []), [category]);

  // The parent reference of a subcategory does not carry "Kein Kundenrabatt": the parent is read for it.
  const parentId = category?.parent?.id ?? null;
  const [parentExcluded, setParentExcluded] = useState<{ id: string; excluded: boolean } | null>(
    null,
  );
  useEffect(() => {
    if (parentId === null) return;
    let cancelled = false;
    get(parentId).then(
      (parentDto) => {
        if (!cancelled) setParentExcluded({ id: parentId, excluded: parentDto.noCustomerDiscount });
      },
      () => undefined,
    );
    return () => {
      cancelled = true;
    };
  }, [get, parentId]);
  const inherited = parentId !== null && parentExcluded?.id === parentId && parentExcluded.excluded;

  const dialogProps = useDetailsConfirm(
    page,
    category,
    async (kind) =>
      kind === "delete"
        ? forDelete(await remove(id, category?.etag ?? ""))
        : forStatusChange(await setActive(id, kind === "reactivate", category?.etag ?? "")),
    categoryOutcomeTexts<Dto>(family, toListItem, (details) => [details]),
  );

  const submit = async (values: CategoryFormValues, etag?: string) => {
    const result = await update(
      id,
      {
        name: values.name,
        proceedsAccountId: values.proceedsAccountId,
        noCustomerDiscount: values.noCustomerDiscount,
      },
      etag ?? "",
    );
    if (result.kind === "saved") {
      const prefix = category?.parent ? `${category.parent.displayName} | ` : "";
      page.setMessage({
        tone: "success",
        text: t("categories.saved", { name: `${prefix}${values.name.trim()}` }),
      });
      page.refresh();
    }
    return toSubmitResult(result);
  };

  const submitSubcategory = async (values: CategoryFormValues) => {
    const result = await createCategory(api, refreshNothing, values);
    if (result.kind === "saved") {
      page.setMessage({
        tone: "success",
        text: t("categories.created", { name: `${category?.name ?? ""} | ${values.name}` }),
      });
      page.refresh();
    }
    return result;
  };

  return (
    <AdminDetailsPage
      state={page.state}
      listPath={LIST_PATH}
      title={t("categories.details.title")}
      goneText={t("categories.details.gone")}
      onRetry={page.retry}
      headingId={page.headingId}
    >
      {(category) => {
        const account = category.proceedsAccount;
        const badge = (
          <>
            {" "}
            <Badge>{t("common.status.inactive")}</Badge>
          </>
        );
        const extra: (readonly [string, ReactNode])[] = [
          [
            category.isCommission && category.parentId !== null
              ? t("categories.form.accountCommission")
              : t("categories.details.account"),
            account ? (
              <>
                <Link to={`/admin/konten/${account.id}`}>
                  {formatAccountLabel(Number(account.accountNumber), account.name)}
                </Link>
                {!account.isActive && badge}
              </>
            ) : (
              "–"
            ),
          ],
        ];
        if (category.parent) {
          extra.push([
            t("categories.details.parent"),
            <>
              <Link to={`/admin/kategorien/${category.parent.id}`}>
                {category.parent.displayName}
              </Link>
              {!category.parent.isActive && badge}
            </>,
          ]);
        }
        extra.push([
          t("categories.details.selectable"),
          t(
            category.isLeaf && !category.isBuiltIn
              ? "categories.details.selectable.yes"
              : "categories.details.selectable.no",
          ),
        ]);
        extra.push([
          t("categories.column.activeArticles"),
          category.activeArticleCount.toLocaleString("de-DE"),
        ]);
        if (inherited && category.parent) {
          extra.push([
            t("categories.details.customerDiscount"),
            t("categories.noCustomerDiscount.inherited", { parent: category.parent.displayName }),
          ]);
        } else if (category.noCustomerDiscount) {
          extra.push([
            t("categories.details.customerDiscount"),
            t("categories.noCustomerDiscount"),
          ]);
        }

        return (
          <>
            <DetailsHeader
              headingId={page.headingId}
              title={category.displayName}
              isActive={category.isActive}
              badge={category.isBuiltIn ? <Badge>{t("categories.builtIn")}</Badge> : undefined}
            >
              {category.isBuiltIn ? (
                <>
                  <RowActionButton
                    tone="success"
                    icon={<FolderPlusIcon />}
                    label={t("categories.action.addSub.label", { name: category.displayName })}
                    onClick={() => setAdding(true)}
                  />
                  <RowActionButton
                    tone="info"
                    icon={<PencilIcon />}
                    label={categoryActionLabels(category.displayName).edit}
                    onClick={() => setEditing(true)}
                  />
                </>
              ) : (
                <AdminRowActions
                  isActive={category.isActive}
                  labels={categoryActionLabels(category.displayName)}
                  onEdit={() => setEditing(true)}
                  onAsk={page.setPending}
                />
              )}
            </DetailsHeader>
            <StatusAndStamps
              isActive={category.isActive}
              extra={extra}
              created={category.created}
              lastChanged={category.lastChanged}
            />
            {category.parentId === null && (
              <RelatedLinks
                heading={t("categories.related.heading")}
                items={category.subcategories.map((sub) => ({
                  id: sub.id,
                  to: `/admin/kategorien/${sub.id}`,
                  label: sub.displayName,
                  isActive: sub.isActive,
                }))}
              />
            )}
            <HistorySection
              loadHistory={() => history(id)}
              refreshKey={`${id}:${page.version}`}
              {...categoryHistoryFormat}
            />
            <ConfirmDialog {...dialogProps} />
            <CategoryFormDialog
              open={editing}
              mode="edit"
              categoryId={id}
              onClose={() => setEditing(false)}
              onSubmit={submit}
              loadAccounts={loadAccounts}
              loadCategory={loadCategory}
              onGone={() => page.leave({ tone: "error", text: t("categories.gone") })}
            />
            {category.isBuiltIn && (
              <CategoryFormDialog
                open={adding}
                mode="add"
                parent={{ ...toListItem(category), proceedsAccount: null }}
                onClose={() => setAdding(false)}
                onSubmit={submitSubcategory}
                loadAccounts={loadAccounts}
                onParentUnavailable={page.refresh}
              />
            )}
            <StatusBar message={page.message} onDismiss={() => page.setMessage(null)} />
          </>
        );
      }}
    </AdminDetailsPage>
  );
}
