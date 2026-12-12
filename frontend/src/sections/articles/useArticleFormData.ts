import { useEffect, useState } from "react";
import type { ApiClient } from "../../api/client";
import { movementName } from "../stock/movementName";
import type { MovementType } from "../stock/types";
import { RETURN_PREFIX, type CategoryOption, type VendorOption } from "./articleFormModel";

/** The name of the movement a delivery returns to ("Lieferung vom …"), for the info line; null while unknown or when there is none. */
export function useMovementTitle(api: ApiClient, returnTo: string | null): string | null {
  const [title, setTitle] = useState<string | null>(null);
  useEffect(() => {
    if (returnTo === null) return;
    const id = returnTo.slice(RETURN_PREFIX.length).split(/[/?#]/)[0] ?? "";
    let cancelled = false;
    api
      .getJson<{ type: MovementType; created: { at: string } }>(
        `/api/stock-movements/${encodeURIComponent(id)}`,
      )
      .then(
        (movement) => {
          if (!cancelled) setTitle(movementName(movement.type, movement.created.at));
        },
        () => {
          if (!cancelled) setTitle(null);
        },
      );
    return () => {
      cancelled = true;
    };
  }, [api, returnTo]);
  return title;
}

export type Lists =
  | { status: "loading" }
  | { status: "ready"; vendors: VendorOption[]; categories: CategoryOption[] }
  | { status: "error" };

/** The vendors and categories the form offers; loaded once per mount. */
export function useFormLists(api: ApiClient): Lists {
  const [lists, setLists] = useState<Lists>({ status: "loading" });

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.getJson<VendorOption[]>("/api/vendors"),
      api.getJson<CategoryOption[]>("/api/categories"),
    ]).then(
      ([vendors, categories]) => {
        if (!cancelled) setLists({ status: "ready", vendors, categories });
      },
      () => {
        if (!cancelled) setLists({ status: "error" });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api]);

  return lists;
}
