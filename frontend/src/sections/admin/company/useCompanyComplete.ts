import { useEffect, useState } from "react";
import { createApiClient } from "../../../api/client";
import { useAuth } from "../../../auth/authContext";

/**
 * Whether the company data are complete (name and address), for the admin tile "Firmendaten"; `null` while loading
 * and when the data cannot be read. The tile is a hint and never blocks the page.
 */
export function useCompanyComplete(): boolean | null {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const [complete, setComplete] = useState<boolean | null>(null);

  useEffect(() => {
    let cancelled = false;
    const api = createApiClient({ auth: client, account, scopes, onSessionExpired });
    api.getJson<{ complete?: boolean }>("/api/company-profile").then(
      (profile) => {
        if (!cancelled) setComplete(profile.complete === true);
      },
      () => {
        if (!cancelled) setComplete(null);
      },
    );
    return () => {
      cancelled = true;
    };
  }, [client, account, scopes, onSessionExpired]);

  return complete;
}
