import { useSyncExternalStore } from "react";

const PHONE_QUERY = "(max-width: 767.98px)";

function subscribe(callback: () => void): () => void {
  const query = window.matchMedia(PHONE_QUERY);
  query.addEventListener("change", callback);
  return () => query.removeEventListener("change", callback);
}

/** True below the 768 px breakpoint (phone layout). */
export function useIsPhone(): boolean {
  return useSyncExternalStore(subscribe, () => window.matchMedia(PHONE_QUERY).matches);
}
