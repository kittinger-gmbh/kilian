import { useCallback, useMemo } from "react";
import { createApiClient } from "../../../../api/client";
import type { components } from "../../../../api/schema";
import { useAuth } from "../../../../auth/authContext";

/**
 * Schema `FiscalConnection` of `contracts/openapi.yaml` (`getFiscalConnection`, FR-047, FR-048). The status is
 * `notConfigured`, `unknown`, `connected`, `unreachable` or `credentialsRejected`; `lastEchoAt` is the time of the last
 * check (`null` when none ran), `httpStatus` its HTTP status (`null` when the cloud did not answer), `refreshed` whether
 * this call ran an echo. Holds no secret.
 */
export type FiscalConnection = components["schemas"]["FiscalConnection"];

/** Reads the fiskaltrust connection status (`fiscal.manage`). `refresh` runs an echo first (at most once a minute). */
export function useFiscalConnection() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );

  /** `GET /api/fiscal/connection`, with `?refresh=true` when the status should be checked now. */
  const load = useCallback(
    (refresh: boolean) =>
      api.getJson<FiscalConnection>(`/api/fiscal/connection${refresh ? "?refresh=true" : ""}`),
    [api],
  );

  return { load };
}
