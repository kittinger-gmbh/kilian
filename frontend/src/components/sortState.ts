export type SortDirection = "asc" | "desc";

/** The sort of a list: one column and a direction; no sort (`undefined`) means the list's default order. */
export interface SortState<K extends string> {
  key: K;
  dir: SortDirection;
}

/** The state after one activation of a column's sort button: ascending, descending, off; another column starts ascending. */
export function nextSort<K extends string>(
  current: SortState<K> | undefined,
  key: K,
): SortState<K> | undefined {
  if (current?.key !== key) {
    return { key, dir: "asc" };
  }
  return current.dir === "asc" ? { key, dir: "desc" } : undefined;
}

/** The state of one column's button: off unless this column is the sorted one. */
export function stateOf<K extends string>(
  current: SortState<K> | undefined,
  key: K,
): "off" | SortDirection {
  return current?.key === key ? current.dir : "off";
}

/** Reads `sort` and `dir` from the address; an unknown column or direction means no sort, `dir` alone is ignored. */
export function readSort<K extends string>(
  params: URLSearchParams,
  keys: readonly K[],
): SortState<K> | undefined {
  const key = keys.find((candidate) => candidate === params.get("sort"));
  if (key === undefined) {
    return undefined;
  }
  const dir = params.get("dir");
  if (dir === null || dir === "asc") {
    return { key, dir: "asc" };
  }
  return dir === "desc" ? { key, dir: "desc" } : undefined;
}

/** Writes `sort` and `dir` only when a sort is active. */
export function writeSort(params: URLSearchParams, sort: SortState<string> | undefined): void {
  if (sort) {
    params.set("sort", sort.key);
    params.set("dir", sort.dir);
  }
}

/** `aria-sort` of a column header: set only on the sorted column. */
export function ariaSortOf<K extends string>(
  current: SortState<K> | undefined,
  key: K,
): "ascending" | "descending" | undefined {
  return current?.key === key ? (current.dir === "asc" ? "ascending" : "descending") : undefined;
}
