import { useCallback } from "react";
import type { ApiClient } from "../../../api/client";
import { ANY_CODE } from "../../../api/useResourceApi";
import type { components } from "../../../api/schema";
import { useActiveCardTerminals } from "../cardTerminals/useCardTerminals";
import type { AdminResourceConfig } from "../useAdminResource";
import type {
  AccountOption,
  CardTerminalOption,
  EditableRegister,
  LocationOption,
} from "./RegisterFormDialog";
import type { Printer } from "../../printers/types";
import type { ReceiptPrinterRef, RegisterDetailsDto, RegisterDto } from "./types";

/**
 * Outcome of a save: `refused` carries the 409 `code` (`dayOpen`, `hasRegisterTransactions`, `accountLocked`),
 * `invalid` the field errors of a 400.
 */
export type RegisterWriteResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "refused"; code: string }
  | { kind: "failed" };

interface StockLocationDto {
  id: string;
  name: string;
  isActive: boolean;
}

type AccountDto = components["schemas"]["ProceedsAccount"];

/** The register resource for `useAdminResource` / `useAdminResourceApi`; the refusals are 409 codes of the writes. */
export const registerResource: AdminResourceConfig<
  RegisterDto,
  RegisterDetailsDto,
  RegisterDto,
  RegisterDetailsDto
> = {
  base: "/api/registers",
  // Any other 409 code is a refusal too (it shows the generic save failure).
  refusals: [ANY_CODE],
  etagFromHeader: true,
  refreshOnUpdateConflict: true,
  toItem: (register) => ({ ...register, balance: Number(register.balance) }),
};

/** What the register form dialog loads: the locations, the asset accounts, the card terminals, the receipt printers and the register to edit. */
export function useRegisterFormLoaders(
  api: ApiClient,
  get: (id: string) => Promise<RegisterDetailsDto>,
) {
  const loadLocations = useCallback(
    async (): Promise<LocationOption[]> =>
      (await api.getJson<StockLocationDto[]>("/api/stock-locations")).map((location) => ({
        id: location.id,
        name: location.name,
        isActive: location.isActive,
      })),
    [api],
  );

  /** The asset accounts (2000 to 2999) only: a register never takes a proceeds account. */
  const loadAccounts = useCallback(
    async (): Promise<AccountOption[]> =>
      (await api.getJson<AccountDto[]>("/api/proceeds-accounts"))
        .filter((a) => a.kind === "asset")
        .map((a) => ({
          id: a.id,
          accountNumber: Number(a.accountNumber),
          name: a.name,
          isActive: a.isActive,
        })),
    [api],
  );

  /** The active card terminals a register can take (feature 013). */
  const loadCardTerminals: () => Promise<CardTerminalOption[]> = useActiveCardTerminals();

  /** The Bondrucker to choose from: the receipt printers of the printer list, each with its status (feature 012). */
  const loadReceiptPrinters = useCallback(
    async (): Promise<ReceiptPrinterRef[]> =>
      (await api.getJson<Printer[]>("/api/printers"))
        .filter((printer) => printer.type === "receipt")
        .map((printer) => ({
          id: printer.id,
          name: printer.name,
          status: printer.status,
          statusMessage: printer.statusMessage,
        })),
    [api],
  );

  const loadRegister = useCallback(
    async (id: string): Promise<EditableRegister> => {
      const dto = await get(id);
      return {
        name: dto.name,
        location: dto.location,
        account: { ...dto.account, accountNumber: Number(dto.account.accountNumber) },
        hasTransactions: dto.hasTransactions,
        cardTerminal: dto.cardTerminal ?? null,
        receiptPrinter: dto.receiptPrinter ?? null,
        etag: dto.etag,
      };
    },
    [get],
  );

  return { loadLocations, loadAccounts, loadCardTerminals, loadReceiptPrinters, loadRegister };
}
