import type { Stamp } from "../../../components/HistoryList";
import type { AccountKind } from "../proceedsAccounts/accountNumber";

/**
 * Register shapes of the contract `specs/010-pos-checkout/contracts/openapi.yaml` (`Register`, `RegisterDetails`,
 * `RegisterInput`). They are not in the generated API types yet (T044 regenerates them); narrowed here until then.
 */
export type DayStatus = "none" | "open";

export interface RegisterLocationRef {
  id: string;
  name: string;
  isActive?: boolean;
}

export interface RegisterAccountRef {
  id: string;
  accountNumber: number | string;
  name: string;
  kind: AccountKind;
  isActive: boolean;
}

export interface RegisterDto {
  id: string;
  name: string;
  location: RegisterLocationRef;
  account: RegisterAccountRef;
  isActive: boolean;
  balance: number | string;
  dayStatus: DayStatus;
  openDayDate: string | null;
  openedAt: string | null;
  etag: string;
}

export interface RegisterDetailsDto extends RegisterDto {
  hasTransactions: boolean;
  created: Stamp;
  lastChanged: Stamp;
}

export interface RegisterInput {
  name: string;
  locationId: string;
  accountId: string;
}
