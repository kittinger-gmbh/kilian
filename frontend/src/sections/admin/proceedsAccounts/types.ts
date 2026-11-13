import type { components } from "../../../api/schema";
import type { AccountKind } from "./accountNumber";

/**
 * The account as the API returns it (contract `ProceedsAccount` of feature 010): `kind` and a nullable `taxRate`
 * are not in the generated types yet (T044 regenerates them); the shape is narrowed here until then.
 */
export type AccountDto = Omit<components["schemas"]["ProceedsAccount"], "taxRate"> & {
  kind: AccountKind;
  taxRate: { id: string; percentage: number | string; isActive: boolean } | null;
};

export type AccountDetailsDto = Omit<components["schemas"]["ProceedsAccountDetails"], "taxRate"> & {
  kind: AccountKind;
  taxRate: { id: string; percentage: number | string; isActive: boolean } | null;
};
