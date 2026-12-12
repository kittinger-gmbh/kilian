import { useCallback, useEffect, useId, useMemo, useState, type ReactNode } from "react";
import { Link, useNavigate, useParams } from "react-router";
import type { components } from "../../../api/schema";
import { useResourceApi } from "../../../api/useResourceApi";
import { BackLink } from "../../../components/BackLink";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import {
  DetailsHeader,
  DetailsPlaceholder,
  StatusAndStamps,
  detailsStyles as styles,
} from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { PauseCircleIcon, PencilIcon, RotateCcwIcon, TrashIcon } from "../../../components/Icons";
import { RelatedLinks } from "../../../components/RelatedLinks";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { useDetails } from "../../../components/useDetails";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import type { CategoryListItem } from "./buildTree";
import { successText } from "./cascade";
import { categoryHistoryFormat } from "./categoryHistory";
import {
  CategoryFormDialog,
  type AccountOption,
  type CategoryFormValues,
  type CategorySubmitResult,
  type EditableCategory,
} from "./CategoryFormDialog";
import { CategoryStatusDialog, type PendingStatus } from "./CategoryStatusDialog";
import { Badge } from "../../../components/Badge";

/** The 409 refusals this page shows a text for. */
const REFUSALS = ["inUse", "hasArticles", "reactivationBlocked"];

type Dto = components["schemas"]["CategoryDetails"];
type AccountDto = components["schemas"]["AccountRef"];

const LIST = "/admin/kategorien";

const toListItem = (dto: Dto): CategoryListItem => ({
  id: dto.id,
  name: dto.name,
  displayName: dto.displayName,
  parentId: dto.parentId,
  proceedsAccount: {
    ...dto.proceedsAccount,
    accountNumber: Number(dto.proceedsAccount.accountNumber),
  },
  isActive: dto.isActive,
  isLeaf: dto.isLeaf,
  subcategoryCount: Number(dto.subcategoryCount),
  activeArticleCount: Number(dto.activeArticleCount),
  etag: dto.etag,
});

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
  const { api, get, history, update, setActive, remove } = useResourceApi(
    "/api/categories",
    REFUSALS,
  );
  const navigate = useNavigate();
  const load = useCallback((categoryId: string) => get<Dto>(categoryId), [get]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const [editing, setEditing] = useState(false);
  const [pendingDelete, setPendingDelete] = useState(false);
  const [pendingStatus, setPendingStatus] = useState<PendingStatus | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const headingId = useId();

  const category = state.status === "ready" ? state.details : null;
  const name = category?.displayName ?? null;
  useEffect(() => {
    document.title = `${name ?? t("categories.details.title")} – KILIAN`;
  }, [name]);
  const family = useMemo(() => (category ? familyOf(category) : []), [category]);

  // The parent reference of a subcategory does not carry "Kein Kundenrabatt": the parent is read for it.
  const parentId = category?.parent?.id ?? null;
  const [parentExcluded, setParentExcluded] = useState<{ id: string; excluded: boolean } | null>(
    null,
  );
  useEffect(() => {
    if (parentId === null) return;
    let cancelled = false;
    get<Dto>(parentId).then(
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

  const leave = (statusMessage: StatusMessage) => navigate(LIST, { state: { statusMessage } });
  const gone = () => leave({ tone: "error", text: t("categories.gone") });

  const loadAccounts = useCallback(async (): Promise<AccountOption[]> => {
    const accounts = await api.getJson<AccountDto[]>("/api/proceeds-accounts");
    return accounts
      .filter((a) => a.isActive && a.kind === "proceeds")
      .map((a) => ({ id: a.id, accountNumber: Number(a.accountNumber), name: a.name }))
      .sort((a, b) => a.accountNumber - b.accountNumber);
  }, [api]);

  const loadCategory = useCallback(
    async (categoryId: string): Promise<EditableCategory> => {
      const dto = await get<Dto>(categoryId);
      const item = toListItem(dto);
      return {
        name: item.name,
        proceedsAccount: item.proceedsAccount,
        parent: dto.parent ?? null,
        noCustomerDiscount: dto.noCustomerDiscount,
        etag: item.etag,
      };
    },
    [get],
  );

  const submit = async (
    values: CategoryFormValues,
    etag?: string,
  ): Promise<CategorySubmitResult> => {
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
      setMessage({
        tone: "success",
        text: t("categories.saved", { name: `${prefix}${values.name.trim()}` }),
      });
      refresh();
      return { kind: "saved" };
    }
    if (result.kind === "invalid" || result.kind === "conflict" || result.kind === "gone") {
      return result;
    }
    return { kind: "failed" };
  };

  const confirmDelete = async (): Promise<boolean> => {
    if (!category) return false;
    const result = await remove(id, category.etag);
    if (
      result.kind === "failed" ||
      result.kind === "invalid" ||
      (result.kind === "refused" && result.code === "reactivationBlocked")
    ) {
      return true;
    }
    setPendingDelete(false);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("categories.conflict") });
      refresh();
    } else if (result.kind === "refused" && result.code === "inUse") {
      setMessage({
        tone: "error",
        text:
          result.count === 1
            ? t("categories.inUse.one")
            : t("categories.inUse.other", { count: result.count }),
      });
    } else if (result.kind === "refused" && result.code === "hasArticles") {
      setMessage({
        tone: "error",
        text: t("categories.hasArticles.delete", {
          name: category.displayName,
          count: result.count,
        }),
      });
    } else {
      leave({ tone: "success", text: t("categories.deleted", { name: category.displayName }) });
    }
    return false;
  };

  const confirmStatus = async (): Promise<boolean> => {
    if (!category || !pendingStatus) return false;
    const { kind } = pendingStatus;
    const result = await setActive(id, kind === "reactivate", category.etag);
    if (
      result.kind === "failed" ||
      result.kind === "invalid" ||
      (result.kind === "refused" && result.code === "inUse") ||
      (result.kind === "refused" && result.code === "reactivationBlocked" && !result.blockedBy)
    ) {
      return true;
    }
    setPendingStatus(null);
    if (result.kind === "saved") {
      const data = result.data as { changed?: { displayName: string }[] } | undefined;
      setMessage({ tone: "success", text: successText(kind, data?.changed ?? [category]) });
      refresh();
    } else if (
      result.kind === "refused" &&
      result.code === "reactivationBlocked" &&
      result.blockedBy
    ) {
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
      refresh();
    } else {
      gone();
    }
    return false;
  };

  if (state.status !== "ready" || !category || !name) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("categories.details.title")}
        goneText={t("categories.details.gone")}
        onRetry={retry}
      />
    );
  }

  const account = category.proceedsAccount;
  const badge = (
    <>
      {" "}
      <Badge>{t("common.status.inactive")}</Badge>
    </>
  );
  const extra: (readonly [string, ReactNode])[] = [
    [
      t("categories.details.account"),
      <>
        <Link to={`/admin/konten/${account.id}`}>
          {formatAccountLabel(Number(account.accountNumber), account.name)}
        </Link>
        {!account.isActive && badge}
      </>,
    ],
  ];
  if (category.parent) {
    extra.push([
      t("categories.details.parent"),
      <>
        <Link to={`/admin/kategorien/${category.parent.id}`}>{category.parent.displayName}</Link>
        {!category.parent.isActive && badge}
      </>,
    ]);
  }
  extra.push([
    t("categories.details.selectable"),
    t(category.isLeaf ? "categories.details.selectable.yes" : "categories.details.selectable.no"),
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
    extra.push([t("categories.details.customerDiscount"), t("categories.noCustomerDiscount")]);
  }

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <DetailsHeader headingId={headingId} title={name} isActive={category.isActive}>
        <RowActionButton
          tone="info"
          icon={<PencilIcon />}
          label={t("categories.action.edit.label", { name })}
          onClick={() => setEditing(true)}
        />
        {category.isActive ? (
          <RowActionButton
            tone="accent"
            icon={<PauseCircleIcon />}
            label={t("categories.action.deactivate.label", { name })}
            onClick={() => setPendingStatus({ kind: "deactivate", category: family[0]! })}
          />
        ) : (
          <RowActionButton
            tone="success"
            icon={<RotateCcwIcon />}
            label={t("categories.action.reactivate.label", { name })}
            onClick={() => setPendingStatus({ kind: "reactivate", category: family[0]! })}
          />
        )}
        <RowActionButton
          tone="danger"
          icon={<TrashIcon />}
          label={t("categories.action.delete.label", { name })}
          onClick={() => setPendingDelete(true)}
        />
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
        refreshKey={`${id}:${version}`}
        {...categoryHistoryFormat}
      />
      <ConfirmDialog
        open={pendingDelete}
        title={pendingDelete ? t("categories.delete.title") : ""}
        body={pendingDelete ? t("categories.delete.body", { name }) : ""}
        confirmLabel={pendingDelete ? t("categories.delete.confirm") : ""}
        tone="danger"
        onCancel={() => setPendingDelete(false)}
        onConfirm={confirmDelete}
      />
      <CategoryStatusDialog
        pending={pendingStatus}
        categories={family}
        onCancel={() => setPendingStatus(null)}
        onConfirm={confirmStatus}
      />
      <CategoryFormDialog
        open={editing}
        mode="edit"
        categoryId={id}
        onClose={() => setEditing(false)}
        onSubmit={submit}
        loadAccounts={loadAccounts}
        loadCategory={loadCategory}
        onGone={gone}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
