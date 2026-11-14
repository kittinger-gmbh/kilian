import { useMemo } from "react";
import { createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type { DayClosing } from "./types";

/**
 * A closing as the closings list and the reopen answer carry it: the contract's `DayClosing` plus `canReopen`, which the
 * server sets for the latest, not yet reopened closing of today's business day (the server's date decides, not the
 * browser clock).
 */
export interface ClosingListItem extends DayClosing {
  canReopen: boolean;
}

/** `GET /api/pos/registers/{id}/closings` (newest first, 50 per page). */
export interface ClosingListPage {
  items: ClosingListItem[];
  page: number;
  totalCount: number;
}

/** Typed calls of the closings list and of reopening (feature 010, US2). */
export interface ClosingsApi {
  listClosings(registerId: string, page: number): Promise<ClosingListPage>;
  reopenClosing(registerId: string, closingId: string): Promise<ClosingListItem>;
}

/** The closings API client, built from the signed-in session like `usePosApi`. */
export function useClosingsApi(): ClosingsApi {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  return useMemo<ClosingsApi>(
    () => ({
      listClosings: (registerId, page) =>
        api.getJson<ClosingListPage>(
          `/api/pos/registers/${encodeURIComponent(registerId)}/closings?${new URLSearchParams({ page: String(page) })}`,
        ),
      reopenClosing: async (registerId, closingId) => {
        const { data } = await api.send<ClosingListItem>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/closings/${encodeURIComponent(closingId)}/reopen`,
        );
        return data as ClosingListItem;
      },
    }),
    [api],
  );
}
