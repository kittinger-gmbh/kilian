import { useCallback, useEffect, useRef, useState } from "react";
import { ConflictError, ValidationError, type ApiClient } from "../../../api/client";
import type { components } from "../../../api/schema";
import type { ResourceResult } from "../../../api/useResourceApi";
import type { AdminResourceConfig } from "../useAdminResource";
import type { CategoryListItem } from "./buildTree";
import type { AccountOption, CategorySubmitResult, EditableCategory } from "./CategoryFormDialog";

export type CategoryDetailsDto = components["schemas"]["CategoryDetails"];

/** Asset accounts (2000 to 2999) are never offered for categories, Verrechnungskonten only for commission subcategories. */
type AccountDto = components["schemas"]["AccountRef"];

export interface CategoryCreateInput {
  name: string;
  proceedsAccountId: string | null;
  parentId?: string;
  noCustomerDiscount: boolean;
}

/** The account with its number as a number; the built-in category has none (feature 017). */
function toAccount(
  account: CategoryDetailsDto["proceedsAccount"] | CategoryListItem["proceedsAccount"],
): CategoryListItem["proceedsAccount"] {
  return account && { ...account, accountNumber: Number(account.accountNumber) };
}

function toItem(category: CategoryListItem): CategoryListItem {
  return {
    ...category,
    subcategoryCount: Number(category.subcategoryCount),
    activeArticleCount: Number(category.activeArticleCount),
    proceedsAccount: toAccount(category.proceedsAccount),
  };
}

/**
 * The category resource for `useAdminResource` / `useAdminResourceApi`; 409 `inUse`, `hasArticles` and
 * `reactivationBlocked` are refusals.
 */
export const categoryResource: AdminResourceConfig<
  CategoryListItem,
  CategoryDetailsDto,
  CategoryListItem,
  CategoryDetailsDto
> = {
  base: "/api/categories",
  refusals: ["inUse", "hasArticles", "reactivationBlocked", "builtInCategory"],
  // The family's ETag changed: the list is stale too.
  refreshOnUpdateConflict: true,
  toItem,
};

/** A delete is refused with `inUse` or `hasArticles`; a refusal that belongs to a status change is a failure. */
export const forDelete = (result: ResourceResult): ResourceResult =>
  result.kind === "refused" && result.code === "reactivationBlocked" ? { kind: "failed" } : result;

/** A status change is refused only for a reactivation with the item that blocks it; anything else is a failure. */
export const forStatusChange = (result: ResourceResult): ResourceResult =>
  result.kind === "refused" &&
  result.code !== "builtInCategory" &&
  (result.code !== "reactivationBlocked" || !result.blockedBy)
    ? { kind: "failed" }
    : result;

/** What the form dialog understands of an edit: a refusal (409) cannot happen on an edit and counts as a failure. */
export const toSubmitResult = (result: ResourceResult): CategorySubmitResult =>
  result.kind === "refused" ? { kind: "failed" } : result;

/** The category as the list shows it, read from the details response (also for the family of a category). */
export const toListItem = (dto: CategoryDetailsDto): CategoryListItem => ({
  id: dto.id,
  name: dto.name,
  displayName: dto.displayName,
  parentId: dto.parentId,
  proceedsAccount: toAccount(dto.proceedsAccount),
  isActive: dto.isActive,
  isLeaf: dto.isLeaf,
  subcategoryCount: Number(dto.subcategoryCount),
  activeArticleCount: Number(dto.activeArticleCount),
  isBuiltIn: dto.isBuiltIn,
  isCommission: dto.isCommission,
  etag: dto.etag,
});

/**
 * Creates a category and refreshes the list. 409 `hasArticles` (a subcategory cannot be added beneath a leaf that
 * has articles) is its own result and leaves the list as it is.
 */
export async function createCategory(
  api: ApiClient,
  refresh: () => Promise<void>,
  input: CategoryCreateInput,
): Promise<CategorySubmitResult> {
  try {
    await api.send<CategoryListItem>("POST", "/api/categories", { body: input });
    await refresh();
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof ValidationError) {
      return { kind: "invalid", errors: error.errors };
    }
    if (error instanceof ConflictError && error.code === "hasArticles") {
      return { kind: "hasArticles", count: error.count ?? 0 };
    }
    return { kind: "failed" };
  }
}

/**
 * The accounts for the form dialog and the category to edit. With `trackActive` (the list page) the accounts are
 * read once on mount and `hasActiveAccount` is `null` until they are known; `false` disables adding (no active
 * account to choose).
 */
export function useCategoryFormLoaders(
  api: ApiClient,
  get: (id: string) => Promise<CategoryDetailsDto>,
  trackActive: boolean,
) {
  const [hasActiveAccount, setHasActiveAccount] = useState<boolean | null>(null);
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  /**
   * The active accounts a category may book on, by number: proceeds accounts, and with `withClearing` (a subcategory of
   * "Kommissionsware") Verrechnungskonten too. With `trackActive` also keeps `hasActiveAccount` current: a top-level
   * category needs a proceeds account.
   */
  const loadAccounts = useCallback(
    async (withClearing = false): Promise<AccountOption[]> => {
      const accounts = (await api.getJson<AccountDto[]>("/api/proceeds-accounts")).filter(
        (a) => a.isActive,
      );
      if (trackActive && active.current) {
        setHasActiveAccount(accounts.some((a) => a.kind === "proceeds"));
      }
      return accounts
        .filter((a) => a.kind === "proceeds" || (withClearing && a.kind === "clearing"))
        .map((a) => ({ id: a.id, accountNumber: Number(a.accountNumber), name: a.name }))
        .sort((a, b) => a.accountNumber - b.accountNumber);
    },
    [api, trackActive],
  );

  useEffect(() => {
    if (trackActive) {
      // A failure here leaves the add button enabled; the server checks the account anyway.
      loadAccounts().catch(() => undefined);
    }
  }, [loadAccounts, trackActive]);

  const loadCategory = useCallback(
    async (id: string): Promise<EditableCategory> => {
      const dto = await get(id);
      const item = toListItem(dto);
      return {
        name: item.name,
        proceedsAccount: item.proceedsAccount,
        parent: dto.parent ?? null,
        noCustomerDiscount: dto.noCustomerDiscount,
        isBuiltIn: item.isBuiltIn,
        isCommission: item.isCommission,
        etag: item.etag,
      };
    },
    [get],
  );

  return { loadAccounts, loadCategory, hasActiveAccount };
}
