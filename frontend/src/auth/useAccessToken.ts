import { useCallback } from "react";
import { useAuth } from "./authContext";

/** Returns a function that yields a fresh access token for the API scope. */
export function useAccessToken(): () => Promise<string> {
  const { client, account, scopes } = useAuth();
  return useCallback(
    async () => (await client.acquireTokenSilent({ account, scopes })).accessToken,
    [client, account, scopes],
  );
}
