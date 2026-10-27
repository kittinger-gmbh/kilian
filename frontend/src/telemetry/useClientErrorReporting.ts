import { useEffect } from "react";
import { useAuth } from "../auth/authContext";
import { installClientErrorTelemetry } from "./clientErrors";

/**
 * Enables global error reporting for the signed-in user. Mounted inside `AuthGate`, so nothing
 * is reported before sign-in (FR-001); the handlers are removed again on unmount.
 */
export function useClientErrorReporting(releaseVersion: string): void {
  const { client, account, scopes } = useAuth();
  useEffect(
    () =>
      installClientErrorTelemetry({
        releaseVersion,
        getAccessToken: async () =>
          (await client.acquireTokenSilent({ account, scopes })).accessToken,
      }),
    [client, account, scopes, releaseVersion],
  );
}
