import { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import { parseDecimal } from "../../components/decimal";
import type { MessageKey } from "../../i18n/de";
import { price, text, uuid } from "./articleQuery";
import type { ArticlePage } from "./types";

export type SearchStatus = "all" | "active" | "inactive";
/** The stock radios of the search: any, total stock above 0, or 0. */
export type SearchStock = "all" | "inStock" | "noStock";

/**
 * The criteria of the advanced search. The address carries them under the API parameter names
 * (`listArticles`), plus `run=1` once a search was submitted.
 */
export interface SearchCriteria {
  name?: string;
  manufacturerNumber?: string;
  vendorId?: string;
  categoryId?: string;
  buyingPriceFrom?: number;
  buyingPriceTo?: number;
  sellingPriceFrom?: number;
  sellingPriceTo?: number;
  ean?: string;
  status: SearchStatus;
  stock: SearchStock;
  /** Stock above 0 at this location; the figure is then listed as "Bestand {Lagerort}". */
  stockLocationId?: string;
  page: number;
}

/** What the person typed or picked; written to the address only by "Suchen". */
export interface SearchDrafts {
  name: string;
  manufacturerNumber: string;
  vendorId: string;
  categoryId: string;
  buyingPriceFrom: string;
  buyingPriceTo: string;
  sellingPriceFrom: string;
  sellingPriceTo: string;
  ean: string;
  status: SearchStatus;
  stock: SearchStock;
  stockLocationId: string;
}

export type SearchField =
  "name" | "manufacturerNumber" | "ean" | "buyingPriceFrom" | "sellingPriceFrom";
/** The German message per field; the page shows it below the field. */
export type SearchErrors = Partial<Record<SearchField, MessageKey>>;

/** Fields in form order; the first invalid one takes focus on submit. */
export const SEARCH_FIELD_ORDER: readonly SearchField[] = [
  "name",
  "manufacturerNumber",
  "buyingPriceFrom",
  "sellingPriceFrom",
  "ean",
];

/**
 * The criteria the compact checkout search leaves out of its query (see `useArticleSearch`'s `compact`).
 * The status stays, so deactivated articles are still listed (as "Deaktiviert", not pickable).
 */
const COMPACT_UNSENT = ["stock", "stockLocationId"] as const;

const EAN_PATTERN = /^[0-9?]{1,13}$/;
const MAX_WORDS = 10;
const MAX_MANUFACTURER_NUMBER_LENGTH = 50;

const EMPTY_DRAFTS: SearchDrafts = {
  name: "",
  manufacturerNumber: "",
  vendorId: "",
  categoryId: "",
  buyingPriceFrom: "",
  buyingPriceTo: "",
  sellingPriceFrom: "",
  sellingPriceTo: "",
  ean: "",
  status: "all",
  stock: "all",
  stockLocationId: "",
};

const priceText = (value: number | undefined) =>
  value === undefined ? "" : String(value).replace(".", ",");

/** Reads the criteria from the address. Unknown or invalid values are dropped; a reversed range too. */
export function parseSearch(params: URLSearchParams): SearchCriteria {
  const page = Number(params.get("page"));
  const range = (from: string, to: string): [number | undefined, number | undefined] => {
    const low = price(params.get(from));
    const high = price(params.get(to));
    return low !== undefined && high !== undefined && low > high
      ? [undefined, undefined]
      : [low, high];
  };
  const [buyingPriceFrom, buyingPriceTo] = range("buyingPriceFrom", "buyingPriceTo");
  const [sellingPriceFrom, sellingPriceTo] = range("sellingPriceFrom", "sellingPriceTo");
  const name = text(params, "name");
  const manufacturerNumber = text(params, "manufacturerNumber");
  const ean = text(params, "ean");
  const status = params.get("status");
  const stockParam = params.get("stock");
  return {
    name: name && name.split(/\s+/).length <= MAX_WORDS ? name : undefined,
    manufacturerNumber:
      manufacturerNumber && manufacturerNumber.length <= MAX_MANUFACTURER_NUMBER_LENGTH
        ? manufacturerNumber
        : undefined,
    vendorId: uuid(params, "vendorId"),
    categoryId: uuid(params, "categoryId"),
    buyingPriceFrom,
    buyingPriceTo,
    sellingPriceFrom,
    sellingPriceTo,
    ean: ean && EAN_PATTERN.test(ean) ? ean : undefined,
    status: status === "active" || status === "inactive" ? status : "all",
    stock: stockParam === "inStock" || stockParam === "noStock" ? stockParam : "all",
    stockLocationId: uuid(params, "stockLocationId"),
    page: Number.isInteger(page) && page >= 1 ? page : 1,
  };
}

/** The query of `GET /api/articles` and the search part of the address; unset criteria are left out. */
export function toSearchParams(criteria: SearchCriteria): URLSearchParams {
  const params = new URLSearchParams();
  const entries: [string, string | number | undefined][] = [
    ["name", criteria.name],
    ["manufacturerNumber", criteria.manufacturerNumber],
    ["vendorId", criteria.vendorId],
    ["categoryId", criteria.categoryId],
    ["buyingPriceFrom", criteria.buyingPriceFrom],
    ["buyingPriceTo", criteria.buyingPriceTo],
    ["sellingPriceFrom", criteria.sellingPriceFrom],
    ["sellingPriceTo", criteria.sellingPriceTo],
    ["ean", criteria.ean],
    ["status", criteria.status],
    ["stock", criteria.stock === "all" ? undefined : criteria.stock],
    ["stockLocationId", criteria.stockLocationId],
    ["page", criteria.page],
  ];
  for (const [key, value] of entries) {
    if (value !== undefined && value !== "") {
      params.set(key, String(value));
    }
  }
  return params;
}

function toDrafts(criteria: SearchCriteria): SearchDrafts {
  return {
    name: criteria.name ?? "",
    manufacturerNumber: criteria.manufacturerNumber ?? "",
    vendorId: criteria.vendorId ?? "",
    categoryId: criteria.categoryId ?? "",
    buyingPriceFrom: priceText(criteria.buyingPriceFrom),
    buyingPriceTo: priceText(criteria.buyingPriceTo),
    sellingPriceFrom: priceText(criteria.sellingPriceFrom),
    sellingPriceTo: priceText(criteria.sellingPriceTo),
    ean: criteria.ean ?? "",
    status: criteria.status,
    stock: criteria.stock,
    stockLocationId: criteria.stockLocationId ?? "",
  };
}

/** A typed price: its value, or the German message why it cannot be used. */
function priceOf(input: string): { value?: number; error?: MessageKey } {
  if (input.trim() === "") {
    return {};
  }
  const parsed = parseDecimal(input);
  if (!parsed) {
    return { error: "articles.error.price.format" };
  }
  if (parsed.decimals > 2) {
    return { error: "articles.error.price.tooManyDecimals" };
  }
  if (parsed.value > 99999.99) {
    return { error: "articles.error.price.outOfRange" };
  }
  return { value: parsed.value };
}

/** The client-side checks of the form; an empty result means the search may be sent. */
export function checkDrafts(drafts: SearchDrafts): SearchErrors {
  const errors: SearchErrors = {};
  const words = drafts.name.trim().split(/\s+/).filter(Boolean).length;
  if (words > MAX_WORDS) {
    errors.name = "articles.search.error.words";
  }
  if (drafts.manufacturerNumber.trim().length > MAX_MANUFACTURER_NUMBER_LENGTH) {
    errors.manufacturerNumber = "articles.error.manufacturerNumber.tooLong";
  }
  const ean = drafts.ean.trim();
  if (ean !== "" && !EAN_PATTERN.test(ean)) {
    errors.ean = "articles.search.error.ean";
  }
  for (const [from, to] of [
    ["buyingPriceFrom", "buyingPriceTo"],
    ["sellingPriceFrom", "sellingPriceTo"],
  ] as const) {
    const low = priceOf(drafts[from]);
    const high = priceOf(drafts[to]);
    const error = low.error ?? high.error;
    if (error) {
      errors[from] = error;
    } else if (low.value !== undefined && high.value !== undefined && low.value > high.value) {
      errors[from] = "articles.search.error.range";
    }
  }
  return errors;
}

/** The criteria the (checked) drafts stand for. */
function criteriaOf(drafts: SearchDrafts): SearchCriteria {
  return {
    name: drafts.name.trim() || undefined,
    manufacturerNumber: drafts.manufacturerNumber.trim() || undefined,
    vendorId: drafts.vendorId || undefined,
    categoryId: drafts.categoryId || undefined,
    buyingPriceFrom: priceOf(drafts.buyingPriceFrom).value,
    buyingPriceTo: priceOf(drafts.buyingPriceTo).value,
    sellingPriceFrom: priceOf(drafts.sellingPriceFrom).value,
    sellingPriceTo: priceOf(drafts.sellingPriceTo).value,
    ean: drafts.ean.trim() || undefined,
    status: drafts.status,
    stock: drafts.stock,
    stockLocationId: drafts.stockLocationId || undefined,
    page: 1,
  };
}

interface Answer {
  key: string;
  data: ArticlePage | null;
  error: { network: boolean; traceId?: string } | null;
}

/**
 * Where the search keeps its state: the query of the criteria (with `run=1` once a search was
 * submitted). The page keeps it in the address, the dialog in memory (research R12).
 */
export interface SearchStore {
  readonly query: URLSearchParams;
  /** Replaces the whole query; `run=1` is part of the query the hook writes. */
  replaceQuery(query: URLSearchParams): void;
}

/** The store of the search page: the query is the address (`replace`, so back and forward stay with the page). */
export function useUrlSearchStore(): SearchStore {
  const [searchParams, setSearchParams] = useSearchParams();
  return useMemo(
    () => ({
      query: searchParams,
      replaceQuery: (query: URLSearchParams) => setSearchParams(query, { replace: true }),
    }),
    [searchParams, setSearchParams],
  );
}

/** The store of the search dialog: the query lives in component state, starting from `initial`. */
export function useMemorySearchStore(initial: URLSearchParams): SearchStore {
  const [query, setQuery] = useState(initial);
  return useMemo(() => ({ query, replaceQuery: setQuery }), [query]);
}

export type ArticleSearch = ReturnType<typeof useArticleSearch>;

/**
 * The advanced article search. The criteria live in the store's query (`replaceQuery`); the results are only
 * fetched once a search was submitted (`run=1`), so a query without `run` shows the form alone. The form's
 * drafts are not sent until "Suchen".
 */
export function useArticleSearch(store: SearchStore, options: { compact?: boolean } = {}) {
  const { api } = useResourceApi("/api/articles");
  const { query: searchParams, replaceQuery } = store;
  const compact = options.compact ?? false;
  const toQuery = useCallback(
    (criteria: SearchCriteria) => {
      const params = toSearchParams(criteria);
      if (compact) {
        // The compact form has no stock or location fields: they are not sent (any stock matches).
        for (const key of COMPACT_UNSENT) {
          params.delete(key);
        }
      }
      return params;
    },
    [compact],
  );
  const criteria = useMemo(() => parseSearch(searchParams), [searchParams]);
  const ran = searchParams.get("run") === "1";
  const urlKey = searchParams.toString();

  const [drafts, setDrafts] = useState<SearchDrafts>(() => toDrafts(criteria));
  const [errors, setErrors] = useState<SearchErrors>({});
  // `ownUrl` is the address this hook wrote last; any other change (back, forward, a link) is
  // external and replaces the drafts. Adjusted while rendering, as in `useArticleList`.
  const [sync, setSync] = useState({ url: urlKey, ownUrl: urlKey });
  if (sync.url !== urlKey) {
    const external = urlKey !== sync.ownUrl;
    setSync({ url: urlKey, ownUrl: external ? urlKey : sync.ownUrl });
    if (external) {
      setDrafts(toDrafts(criteria));
      setErrors({});
    }
  }

  const writeAddress = useCallback(
    (params: URLSearchParams) => {
      params.set("run", "1");
      setSync((current) => ({ ...current, ownUrl: params.toString() }));
      replaceQuery(params);
    },
    [replaceQuery],
  );

  // Every submit counts, also one that repeats the criteria of the address.
  const [submitCount, setSubmitCount] = useState(0);

  /** "Suchen": checks the drafts; on success writes them to the address and returns no errors. */
  const submit = useCallback((): SearchErrors => {
    const found = checkDrafts(drafts);
    setErrors(found);
    if (Object.keys(found).length === 0) {
      writeAddress(toQuery(criteriaOf(drafts)));
      setSubmitCount((current) => current + 1);
    }
    return found;
  }, [drafts, toQuery, writeAddress]);

  const changeDrafts = useCallback(
    (change: Partial<SearchDrafts>) => setDrafts((current) => ({ ...current, ...change })),
    [],
  );

  const reset = useCallback(() => {
    setDrafts(EMPTY_DRAFTS);
    setErrors({});
    setSync((current) => ({ ...current, ownUrl: "" }));
    replaceQuery(new URLSearchParams());
  }, [replaceQuery]);

  const setPage = useCallback(
    (page: number) => writeAddress(toQuery({ ...criteria, page })),
    [criteria, toQuery, writeAddress],
  );

  const [attempt, setAttempt] = useState(0);
  const query = ran ? toQuery(criteria).toString() : null;
  const key = `${attempt}:${query}`;
  const [answer, setAnswer] = useState<Answer | null>(null);

  const retry = useCallback(() => setAttempt((current) => current + 1), []);

  useEffect(() => {
    if (query === null) {
      return;
    }
    const controller = new AbortController();
    api.getJson<ArticlePage>(`/api/articles?${query}`, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) {
          setAnswer({ key, data, error: null });
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted && !(error instanceof SessionExpiredError)) {
          setAnswer({
            key,
            data: null,
            error: {
              network: error instanceof NetworkError,
              traceId: error instanceof ApiError ? error.traceId : undefined,
            },
          });
        }
      },
    );
    return () => controller.abort();
  }, [api, key, query]);

  const loading = query !== null && answer?.key !== key;

  return {
    criteria,
    ran,
    drafts,
    errors,
    changeDrafts,
    submit,
    submitCount,
    reset,
    setPage,
    retry,
    data: answer?.data ?? null,
    loading,
    error: loading ? null : (answer?.error ?? null),
  };
}
