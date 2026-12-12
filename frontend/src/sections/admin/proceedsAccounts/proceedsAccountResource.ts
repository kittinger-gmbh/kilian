import { useCallback } from "react";
import type { ApiClient } from "../../../api/client";
import type { components } from "../../../api/schema";
import type { ResourceResult } from "../../../api/useResourceApi";
import type { AdminResourceConfig } from "../useAdminResource";
import type {
  EditableAccount,
  ProceedsAccountSubmitResult,
  TaxRateOption,
} from "./ProceedsAccountFormDialog";
import type { ProceedsAccountListItem } from "./ProceedsAccountList";
import type { AccountDetailsDto, AccountDto } from "./types";

type TaxRateDto = components["schemas"]["TaxRate"];

function toItem(account: AccountDto): ProceedsAccountListItem {
  return {
    ...account,
    accountNumber: Number(account.accountNumber),
    categoryCount: Number(account.categoryCount),
    taxRate: account.taxRate
      ? { ...account.taxRate, percentage: Number(account.taxRate.percentage) }
      : null,
  };
}

/** The account resource for `useAdminResource` / `useAdminResourceApi`; 409 `inUse` and `reactivationBlocked` are refusals. */
export const proceedsAccountResource: AdminResourceConfig<
  ProceedsAccountListItem,
  AccountDetailsDto,
  AccountDto,
  AccountDetailsDto
> = {
  base: "/api/proceeds-accounts",
  refusals: ["inUse", "reactivationBlocked"],
  toItem,
};

/** The list in account number order. */
export const byAccountNumber = (items: readonly ProceedsAccountListItem[]) =>
  [...items].sort((a, b) => a.accountNumber - b.accountNumber);

/** What the form dialog understands of a save: a refusal (409) cannot happen on an edit and counts as a failure. */
export const toSubmitResult = (result: ResourceResult): ProceedsAccountSubmitResult =>
  result.kind === "refused" ? { kind: "failed" } : result;

/** What the edit dialog needs of the account (read from the details response). */
export function toEditableAccount(dto: AccountDetailsDto): EditableAccount {
  return {
    accountNumber: Number(dto.accountNumber),
    name: dto.name,
    kind: dto.kind,
    taxRate: dto.taxRate ? { ...dto.taxRate, percentage: Number(dto.taxRate.percentage) } : null,
    etag: dto.etag,
  };
}

/** The tax rates for the add dialog and the account to edit. */
export function useProceedsAccountFormLoaders(
  api: ApiClient,
  get: (id: string) => Promise<AccountDetailsDto>,
) {
  /** The active tax rates, highest first. */
  const loadTaxRates = useCallback(
    async (): Promise<TaxRateOption[]> =>
      (await api.getJson<TaxRateDto[]>("/api/tax-rates"))
        .filter((r) => r.isActive)
        .map((r) => ({ id: r.id, percentage: Number(r.percentage) }))
        .sort((a, b) => b.percentage - a.percentage),
    [api],
  );

  const loadAccount = useCallback(async (id: string) => toEditableAccount(await get(id)), [get]);

  return { loadTaxRates, loadAccount };
}
