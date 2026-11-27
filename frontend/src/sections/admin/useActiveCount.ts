import { useEffect, useState } from "react";
import { createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";

/**
 * Number of active items of a list endpoint (`path` such as "/api/vendors"), or `null` while
 * loading and when the list cannot be read: the count is a hint and never blocks the page.
 * `countAll`: every item counts (lists without `isActive`, such as the printers).
 */
export function useActiveCount(path: string, countAll = false): number | null {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const [count, setCount] = useState<number | null>(null);

  useEffect(() => {
    let cancelled = false;
    const api = createApiClient({ auth: client, account, scopes, onSessionExpired });
    api.getJson<{ isActive?: boolean }[]>(path).then(
      (items) => {
        if (!cancelled) {
          setCount(countAll ? items.length : items.filter((item) => item.isActive).length);
        }
      },
      () => {
        if (!cancelled) {
          setCount(null);
        }
      },
    );
    return () => {
      cancelled = true;
    };
  }, [client, account, scopes, onSessionExpired, path, countAll]);

  return count;
}
