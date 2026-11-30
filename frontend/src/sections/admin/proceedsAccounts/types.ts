import type { components } from "../../../api/schema";

/** The account as the API returns it (contract `ProceedsAccount`: `kind`, nullable `taxRate` for asset accounts). */
export type AccountDto = components["schemas"]["ProceedsAccount"];

/** The account details (contract `ProceedsAccountDetails`): the account plus the categories using it and the stamps. */
export type AccountDetailsDto = components["schemas"]["ProceedsAccountDetails"];
