import { useEffect, useRef, useState } from "react";
import { t } from "../i18n/de";
import type { SortState } from "./sortState";

/**
 * The text for a polite live region: what the sort is now, said once after a change of the sort has been shown (the
 * list is no longer loading). Empty on first load and while nothing changed.
 */
export function useSortAnnouncement<K extends string>(
  sort: SortState<K> | undefined,
  columnOf: (key: K) => string,
  loading: boolean,
): string {
  const serialized = sort ? `${sort.key}:${sort.dir}` : "";
  const previous = useRef(serialized);
  const pending = useRef(false);
  const [message, setMessage] = useState("");

  useEffect(() => {
    if (serialized !== previous.current) {
      previous.current = serialized;
      pending.current = true;
    }
    if (pending.current && !loading) {
      pending.current = false;
      setMessage(
        sort
          ? t(sort.dir === "asc" ? "sort.announce.asc" : "sort.announce.desc", {
              column: columnOf(sort.key),
            })
          : t("sort.announce.off"),
      );
    }
  }, [serialized, loading, sort, columnOf]);

  return message;
}
