import { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import { parseDecimal } from "../../components/decimal";
import { orderedRange } from "../../components/rangeText";
import {
  changeCriteria,
  parseCriteria,
  toApiParams,
  toSearchParams,
  type ArticleCriteria,
} from "./articleQuery";
import type { ArticlePage } from "./types";

const DEBOUNCE_MS = 300;

/** What the person typed into the text fields; written to the address after the debounce. */
export interface Drafts {
  q: string;
  name: string;
  sellingPriceFrom: string;
  sellingPriceTo: string;
}

const EMPTY_DRAFTS: Drafts = { q: "", name: "", sellingPriceFrom: "", sellingPriceTo: "" };

const priceText = (value: number | undefined) =>
  value === undefined ? "" : String(value).replace(".", ",");

function toDrafts(criteria: ArticleCriteria): Drafts {
  return {
    q: criteria.q ?? "",
    name: criteria.name ?? "",
    sellingPriceFrom: priceText(criteria.sellingPriceFrom),
    sellingPriceTo: priceText(criteria.sellingPriceTo),
  };
}

/** The criteria the drafts stand for; unusable text counts as not set and a reversed price range is swapped. */
function draftCriteria(
  drafts: Drafts,
): Pick<ArticleCriteria, "q" | "name" | "sellingPriceFrom" | "sellingPriceTo"> {
  const params = new URLSearchParams();
  params.set("q", drafts.q);
  params.set("name", drafts.name);
  for (const key of ["sellingPriceFrom", "sellingPriceTo"] as const) {
    const parsed = parseDecimal(drafts[key]);
    if (parsed) {
      params.set(key, String(parsed.value));
    }
  }
  const { q, name, sellingPriceFrom, sellingPriceTo } = parseCriteria(params);
  return { q, name, sellingPriceFrom, sellingPriceTo };
}

type TextCriteria = ReturnType<typeof draftCriteria>;

const sameText = (a: TextCriteria, b: TextCriteria) =>
  a.q === b.q &&
  a.name === b.name &&
  a.sellingPriceFrom === b.sellingPriceFrom &&
  a.sellingPriceTo === b.sellingPriceTo;

export interface ListError {
  network: boolean;
  traceId?: string;
}

/** The latest answer (or failure) of the request identified by `key`. */
interface Answer {
  key: string;
  data: ArticlePage | null;
  error: ListError | null;
}

function describe(error: unknown): ListError {
  return {
    network: error instanceof NetworkError,
    traceId: error instanceof ApiError ? error.traceId : undefined,
  };
}

/**
 * The article list: criteria and page live in the address (`replace`, so typing does not flood the
 * history); the text fields are debounced by 300 ms; a request that is replaced is aborted. While the
 * next answer is on its way, `data` still holds the previous one.
 */
export function useArticleList() {
  const { api } = useResourceApi("/api/articles");
  const [searchParams, setSearchParams] = useSearchParams();
  const criteria = useMemo(() => parseCriteria(searchParams), [searchParams]);
  const urlKey = searchParams.toString();

  const [drafts, setDrafts] = useState<Drafts>(() => toDrafts(criteria));
  // `ownUrl` is the address this hook wrote last; any other change (back, forward, a link) is
  // external and replaces the drafts. Adjusted while rendering, so the fields never show stale text.
  const [sync, setSync] = useState({ url: urlKey, ownUrl: urlKey });
  if (sync.url !== urlKey) {
    const external = urlKey !== sync.ownUrl;
    setSync({ url: urlKey, ownUrl: external ? urlKey : sync.ownUrl });
    if (external) {
      setDrafts(toDrafts(criteria));
    }
  }

  const typed = useMemo(() => draftCriteria(drafts), [drafts]);

  const navigateTo = useCallback(
    (next: ArticleCriteria) => {
      const params = toSearchParams(next);
      setSync((current) => ({ ...current, ownUrl: params.toString() }));
      setSearchParams(params, { replace: true });
    },
    [setSearchParams],
  );

  useEffect(() => {
    if (sameText(typed, draftCriteria(toDrafts(criteria)))) {
      return;
    }
    const timer = window.setTimeout(
      () => navigateTo(changeCriteria({ ...criteria, ...typed }, {})),
      DEBOUNCE_MS,
    );
    return () => window.clearTimeout(timer);
  }, [typed, criteria, navigateTo]);

  const [attempt, setAttempt] = useState(0);
  const query = toApiParams(criteria).toString();
  const key = `${attempt}:${query}`;
  const [answer, setAnswer] = useState<Answer | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    api.getJson<ArticlePage>(`/api/articles?${query}`, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) {
          setAnswer({ key, data, error: null });
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted && !(error instanceof SessionExpiredError)) {
          setAnswer((current) => ({ key, data: current?.data ?? null, error: describe(error) }));
        }
      },
    );
    return () => controller.abort();
  }, [api, key, query]);

  const loading = answer?.key !== key;
  const data = answer?.data ?? null;

  // Nothing matches among the active articles: ask whether deactivated ones would.
  const noActiveMatch =
    !loading && !answer?.error && data !== null && data.matchCount === 0 && data.totalCount > 0;
  const probeQuery =
    noActiveMatch && !criteria.inactive
      ? toApiParams({ ...criteria, inactive: true, page: 1 }).toString()
      : null;
  const [probe, setProbe] = useState<{ query: string; found: boolean } | null>(null);

  useEffect(() => {
    if (probeQuery === null) {
      return;
    }
    const controller = new AbortController();
    api.getJson<ArticlePage>(`/api/articles?${probeQuery}`, { signal: controller.signal }).then(
      (page) => {
        if (!controller.signal.aborted) {
          setProbe({ query: probeQuery, found: page.matchCount > 0 });
        }
      },
      () => {
        if (!controller.signal.aborted) {
          setProbe({ query: probeQuery, found: false });
        }
      },
    );
    return () => controller.abort();
  }, [api, probeQuery]);

  /** `null` while unknown; true when only deactivated articles match the criteria. */
  const onlyInactiveMatch = probeQuery !== null && probe?.query === probeQuery ? probe.found : null;

  /** Applies a change of a quick filter or the switch at once (pending text is applied with it). */
  const apply = useCallback(
    (change: Partial<Omit<ArticleCriteria, "page">>) =>
      navigateTo(changeCriteria({ ...criteria, ...typed }, change)),
    [criteria, typed, navigateTo],
  );
  const setDraft = useCallback(
    (field: keyof Drafts, value: string) =>
      setDrafts((current) => ({ ...current, [field]: value })),
    [],
  );
  /** A price range typed the wrong way round is put in order when its popover closes. */
  const normalizePrice = useCallback(
    () =>
      setDrafts((current) => {
        const [sellingPriceFrom, sellingPriceTo] = orderedRange(
          current.sellingPriceFrom,
          current.sellingPriceTo,
        );
        return { ...current, sellingPriceFrom, sellingPriceTo };
      }),
    [],
  );
  const setPage = useCallback(
    (page: number) => navigateTo({ ...criteria, page }),
    [criteria, navigateTo],
  );
  const reset = useCallback(() => {
    setDrafts(EMPTY_DRAFTS);
    // The sort is not a filter: "Filter zurücksetzen" keeps it.
    navigateTo({ page: 1, sort: criteria.sort });
  }, [criteria.sort, navigateTo]);
  const retry = useCallback(() => setAttempt((current) => current + 1), []);

  const filterCount = [
    typed.name,
    criteria.vendorId,
    criteria.categoryId,
    criteria.stock,
    typed.sellingPriceFrom,
    typed.sellingPriceTo,
  ].filter((value) => value !== undefined).length;
  const hasCriteria = filterCount > 0 || typed.q !== undefined || criteria.inactive === true;

  return {
    criteria,
    drafts,
    setDraft,
    normalizePrice,
    apply,
    setPage,
    reset,
    retry,
    data,
    loading,
    error: loading ? null : (answer?.error ?? null),
    onlyInactiveMatch,
    filterCount,
    hasCriteria,
  };
}
