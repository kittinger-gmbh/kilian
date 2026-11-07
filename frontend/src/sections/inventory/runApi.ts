import { useMemo } from "react";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
  type ApiClient,
} from "../../api/client";
import { useAuth } from "../../auth/authContext";
import { t } from "../../i18n/de";
import { formatCalendarDate } from "./inventoryTexts";
import type { InventoryRunDetails } from "./types";

/** The body of `createInventoryRun` and `updateInventoryRun`. */
export interface RunInput {
  locationId: string;
  /** `yyyy-MM-dd` */
  inventoryDate: string;
}

/**
 * Outcome of a run write. `saved` carries the run as the server answered (the new ETag and status); `refused` carries
 * the 409 with its code; `conflict` is 412 (the run changed; `current` is the stored run when the server sent it);
 * `invalid` carries field errors (400).
 */
export type RunWriteResult =
  | { kind: "saved"; run?: InventoryRunDetails }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "refused"; error: ConflictError }
  | { kind: "conflict"; current?: InventoryRunDetails }
  | { kind: "gone" }
  | { kind: "failed" };

/** Sends one write with the given ETag (`If-Match`) and maps the outcome; never throws except for a session expiry. */
export async function writeRun(
  api: ApiClient,
  method: "POST" | "PUT" | "DELETE",
  path: string,
  body?: unknown,
  etag?: string,
): Promise<RunWriteResult> {
  try {
    const { data } = await api.send<InventoryRunDetails>(method, path, { body, etag });
    return { kind: "saved", run: data };
  } catch (error) {
    if (error instanceof ValidationError) {
      return { kind: "invalid", errors: error.errors };
    }
    if (error instanceof ConflictError) {
      return { kind: "refused", error };
    }
    if (error instanceof PreconditionFailedError) {
      const current = error.current as InventoryRunDetails | undefined;
      return { kind: "conflict", current: current?.id ? current : undefined };
    }
    if (error instanceof NotFoundError) {
      return { kind: "gone" };
    }
    return { kind: "failed" };
  }
}

/** The authenticated API client of the inventory pages (memoised per session). */
export function useInventoryApi(): ApiClient {
  const { client, account, scopes, onSessionExpired } = useAuth();
  return useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
}

/**
 * The German text of a refusal. `locationName` names the location for `dateNotAfterBooked`, which the server does not
 * repeat. Codes without a text fall back to the generic save failure.
 */
export function refusalText(error: ConflictError, locationName?: string): string {
  switch (error.code) {
    case "runExists":
      return error.run
        ? t("inventory.refusal.runExists", {
            location: error.run.location.name,
            date: formatCalendarDate(error.run.inventoryDate),
          })
        : t("common.saveFailed");
    case "dateNotAfterBooked":
      return error.lastBookedDate
        ? t("inventory.refusal.dateNotAfterBooked", {
            date: formatCalendarDate(error.lastBookedDate),
            location: locationName ?? "",
          })
        : t("common.saveFailed");
    case "locked":
      return t("inventory.refusal.locked");
    case "hasEntries":
      return t("inventory.refusal.hasEntries", { count: error.count ?? 0 });
    case "booked":
      return t("inventory.refusal.booked");
    case "notOpen":
      return t("inventory.refusal.notOpen");
    case "notClosed":
      return t("inventory.refusal.notClosed");
    case "tooEarly":
      return error.closableFrom
        ? t("inventory.refusal.tooEarly", { date: formatCalendarDate(error.closableFrom) })
        : t("common.saveFailed");
    default:
      return t("common.saveFailed");
  }
}

/** Local calendar day as `yyyy-MM-dd`. */
export function todayIso(): string {
  return formatIso(new Date(), false);
}

/** The day `offset` days after the `yyyy-MM-dd` day, without a time zone conversion. */
export function addDays(isoDate: string, offset: number): string {
  const [year, month, day] = isoDate.split("-").map(Number) as [number, number, number];
  return formatIso(new Date(Date.UTC(year, month - 1, day + offset)), true);
}

function formatIso(date: Date, utc: boolean): string {
  const pad = (n: number) => String(n).padStart(2, "0");
  const year = utc ? date.getUTCFullYear() : date.getFullYear();
  const month = (utc ? date.getUTCMonth() : date.getMonth()) + 1;
  const day = utc ? date.getUTCDate() : date.getDate();
  return `${year}-${pad(month)}-${pad(day)}`;
}

/** The first day a run can be closed: the day after its Stichtag. */
export function closableFrom(inventoryDate: string): string {
  return addDays(inventoryDate, 1);
}

/** A run can be closed from the day after its Stichtag on (the server checks the same rule). */
export function isClosableToday(inventoryDate: string): boolean {
  return todayIso() >= closableFrom(inventoryDate);
}
