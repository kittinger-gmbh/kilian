import { useCallback, useMemo } from "react";
import {
  namedItemRefusals,
  type CorrectionDirection,
  type NamedItemConfig,
} from "./namedItemConfig";
import { useAdminResource, type AdminResourceConfig } from "../useAdminResource";

/** One row of the list: `fixedKind` is only set on movement reasons. */
export interface NamedItem {
  id: string;
  name: string;
  isActive: boolean;
  etag: string;
  fixedKind?: string | null;
  /** Only set on movement reasons. */
  correctionDirection?: CorrectionDirection;
}

/** Loads the list of one kind and creates items; single-item writes go through `resource` (see useResourceApi). */
export function useNamedItems(config: NamedItemConfig) {
  const resourceConfig = useMemo<AdminResourceConfig<NamedItem>>(
    () => ({ base: config.base, refusals: namedItemRefusals }),
    [config.base],
  );
  const { state, reload, refresh, create: createItem, resource } = useAdminResource(resourceConfig);

  const create = useCallback(
    (name: string, correctionDirection?: CorrectionDirection) =>
      createItem(
        correctionDirection ? { name: name.trim(), correctionDirection } : { name: name.trim() },
      ),
    [createItem],
  );

  return { state, reload, refresh, create, resource };
}
