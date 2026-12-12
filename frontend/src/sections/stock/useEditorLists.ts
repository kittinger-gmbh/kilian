import { useCallback, useEffect, useState } from "react";
import type { ApiClient } from "../../api/client";
import type { LocationRef, MovementReason, VendorRef } from "./types";

export type Lists =
  | { status: "loading" }
  | { status: "error" }
  | { status: "ready"; vendors: VendorRef[]; locations: LocationRef[]; reasons: MovementReason[] };

/**
 * The vendors, locations and movement reasons the headers offer (active ones; chosen deactivated ones are added by the header).
 * The reasons are only read by corrections, so their failure does not block the other types.
 */
export function useEditorLists(api: ApiClient) {
  const [lists, setLists] = useState<Lists>({ status: "loading" });
  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.getJson<VendorRef[]>("/api/vendors"),
      api.getJson<LocationRef[]>("/api/stock-locations"),
      api.getJson<MovementReason[]>("/api/movement-reasons").catch((): MovementReason[] => []),
    ]).then(
      ([vendors, locations, reasons]) => {
        if (!cancelled) setLists({ status: "ready", vendors, locations, reasons });
      },
      () => {
        if (!cancelled) setLists({ status: "error" });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api]);

  /** Reads the reasons again: a refused direction means a reason changed since this page loaded. */
  const reloadReasons = useCallback(() => {
    api.getJson<MovementReason[]>("/api/movement-reasons").then(
      (reasons) =>
        setLists((current) => (current.status === "ready" ? { ...current, reasons } : current)),
      () => undefined,
    );
  }, [api]);

  return { lists, reloadReasons };
}
