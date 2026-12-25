// Shared helpers of the till customer tests (feature 015, US2). Contract: specs/015-customer-management/contracts/openapi.yaml
// (`TillCustomer`, `DiscountLevelRef`, `CustomerRefusal`, `POST /api/customers/card-lookup`, `POST /api/customers/search`).
//
// Card numbers are valid EAN-13 of the customer range (prefix 2147391); the check digits are computed by hand (EAN-13).
// The article answers of the lookup carry `customerDiscountEligible` (contract `LookupArticle`).

import { vi } from "vitest";
import type { SaleInput } from "../../../src/sections/pos/types";
import {
  CATEGORY_ID,
  EAN_KERZE,
  EAN_UNBEKANNT,
  KERZE,
  VENDOR_ID,
  json,
  servePos,
} from "./posTestUtils";

/** The till's view of a customer (`TillCustomer`): never email, phone or street. */
export interface TillCustomerFixture {
  id: string;
  displayName: string;
  plz: string | null;
  place: string | null;
  cardNumber: string;
  discountLevel: { id: string; name: string; percent: number } | null;
}

export const CARD_ERIKA = "2147391000016";
/** Valid, issued to no customer. */
export const CARD_UNKNOWN = "2147391000238";
/** Valid, issued to a deactivated customer. */
export const CARD_INACTIVE = "2147391000504";
/** Customer range, wrong check digit (the correct one is 6). */
export const CARD_WRONG_CHECK = "2147391000017";

export const CUSTOMER_ERIKA_ID = "0195f6a0-0000-7000-8000-0000000000c1";
export const CUSTOMER_MAX_ID = "0195f6a0-0000-7000-8000-0000000000c2";
export const LEVEL_STAMMKUNDE_ID = "0195f6a0-0000-7000-8000-0000000000a1";
export const LEVEL_VIELKUNDE_ID = "0195f6a0-0000-7000-8000-0000000000a2";

/** Erika Muster, level "Stammkunde" with 10 %. */
export const ERIKA: TillCustomerFixture = {
  id: CUSTOMER_ERIKA_ID,
  displayName: "Erika Muster",
  plz: "10115",
  place: "Berlin",
  cardNumber: CARD_ERIKA,
  discountLevel: { id: LEVEL_STAMMKUNDE_ID, name: "Stammkunde", percent: 10 },
};

/** Max Beispiel, level "Vielkunde" with 15 %: the replacement of Erika in the replace tests. */
export const MAX: TillCustomerFixture = {
  id: CUSTOMER_MAX_ID,
  displayName: "Max Beispiel",
  plz: "20095",
  place: "Hamburg",
  cardNumber: "2147391000511",
  discountLevel: { id: LEVEL_VIELKUNDE_ID, name: "Vielkunde", percent: 15 },
};

/** The eligible article of the scan (Stumpenkerze rot, 9,90 €). */
export const KERZE_ELIGIBLE = { ...KERZE, customerDiscountEligible: true };

/** An article in a category marked "kein Kundenrabatt": valid EAN, active, 5,00 €. */
export const DUFT_EXCLUDED = {
  ...KERZE,
  id: "0195f6a0-0000-7000-8000-0000000000d3",
  name: "Duftkerze",
  eans: [EAN_UNBEKANNT],
  mainEan: EAN_UNBEKANNT,
  sellingPrice: 5,
  customerDiscountEligible: false,
};

export const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
  json(status, { status, title: code, code, ...extra });

export interface TillOptions {
  /** Answers `POST …/sales`; default: the 010 answer of `servePos`. */
  sale?: (body: SaleInput) => Response | Promise<Response>;
  /** Answers `POST /api/customers/card-lookup` for a card number; default: 404 `unknownCard`. */
  card?: (cardNumber: string) => Response;
  /** Answers `POST /api/customers/search` for a term; default: no matches. */
  search?: (term: string) => Response;
  /** Answers `GET /api/articles` (the advanced article search); default: the 010 search page of `servePos`. */
  articleSearch?: () => Response;
}

/**
 * One row of the advanced article search as `GET /api/articles` answers it today: without `customerDiscountEligible`, which the
 * till needs to know whether a customer discount may apply (the defect of research R11).
 */
const searchRow = (id: string, name: string, sellingPrice: number) => ({
  id,
  name,
  manufacturerNumber: null,
  vendor: { id: VENDOR_ID, name: "Dekowelt", isActive: true },
  category: { id: CATEGORY_ID, displayName: "Kerzen", isActive: true },
  buyingPrice: 2.5,
  sellingPrice,
  isActive: true,
  stockTotal: 4,
  etag: '"a1"',
});

/** The advanced search for "Kerze": the Stumpenkerze rot and the Duftkerze of a category marked "kein Kundenrabatt". */
export const SEARCH_ELIGIBILITY_PAGE = {
  items: [searchRow(KERZE.id, "Stumpenkerze rot", 9.9), searchRow(DUFT_EXCLUDED.id, DUFT_EXCLUDED.name, 5)],
  page: 1,
  pageSize: 50,
  pageCount: 1,
  matchCount: 2,
  totalCount: 2,
};

/**
 * The 010 point-of-sale fake (`servePos`) plus the customer endpoints and two lookup answers: `EAN_KERZE` is the eligible
 * article, `EAN_UNBEKANNT` the excluded one. Returns the mock for call checks.
 */
export function serveTill(options: TillOptions = {}) {
  const base = servePos({ sale: options.sale });
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const parsed = new URL(url, "http://localhost");
    const path = parsed.pathname;
    if (method === "GET" && path === "/api/articles/lookup") {
      const input = parsed.searchParams.get("input");
      if (input === EAN_KERZE)
        return Promise.resolve(json(200, { kind: "ean", match: KERZE_ELIGIBLE }));
      if (input === EAN_UNBEKANNT)
        return Promise.resolve(json(200, { kind: "ean", match: DUFT_EXCLUDED }));
    }
    if (method === "GET" && path === "/api/articles" && options.articleSearch)
      return Promise.resolve(options.articleSearch());
    if (method === "POST" && path === "/api/customers/card-lookup") {
      const body = JSON.parse(String(init?.body)) as { cardNumber: string };
      return Promise.resolve(
        options.card
          ? options.card(body.cardNumber)
          : problem(404, "unknownCard", { cardNumber: body.cardNumber }),
      );
    }
    if (method === "POST" && path === "/api/customers/search") {
      const body = JSON.parse(String(init?.body)) as { term: string };
      return Promise.resolve(options.search ? options.search(body.term) : json(200, []));
    }
    return base(url, init);
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

/** The bodies of the POST requests to `path`, in order. */
export function postsTo(fetchMock: ReturnType<typeof vi.fn>, path: string): unknown[] {
  return fetchMock.mock.calls
    .filter(
      ([url, init]) =>
        init?.method === "POST" && new URL(String(url), "http://localhost").pathname === path,
    )
    .map(([, init]) => JSON.parse(String(init?.body)));
}
