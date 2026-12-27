// Shared helpers of the point-of-sale unit tests (feature 010). Fixtures follow specs/010-pos-checkout/contracts.
//
// Test hooks the implementation must keep (named here once, used by several test files):
//   - the sales screen root has `data-layout="split"` (min-width 1024 px, see `setLayout`) or `"stacked"`;
//   - a basket line is an element with `data-testid="basket-line"`;
//   - the register tiles are buttons whose accessible name starts with the register name and whose
//     `aria-pressed` is "true" for the preselected tile.

import { render } from "@testing-library/react";
import type { AccountInfo } from "@azure/msal-browser";
import type { ReactElement } from "react";
import { RouterProvider, createMemoryRouter, type RouteObject } from "react-router";
import { vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { formatEuro } from "../../../src/lib/formatEuro";
import type {
  LookupResult,
  PosArticle,
  Register,
  SaleInput,
} from "../../../src/sections/pos/types";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";

/** German money text as the screens show it, "9,90 €" with the no-break space of Intl. */
export const eur = (value: number) => formatEuro(value);

export const REGISTER_ID = "0195f6a0-0000-7000-8000-000000000001";
export const REGISTER_2_ID = "0195f6a0-0000-7000-8000-000000000002";
export const REGISTER_3_ID = "0195f6a0-0000-7000-8000-000000000003";
export const LOCATION_ID = "00000000-0000-0000-0000-0000000000e1";
export const ACCOUNT_ID = "00000000-0000-0000-0000-0000000000b2";
export const VENDOR_ID = "00000000-0000-0000-0000-0000000000a1";
export const CATEGORY_ID = "00000000-0000-0000-0000-0000000000c1";
export const KERZE_ID = "0195f6a0-0000-7000-8000-0000000000d1";
export const AUSLAUF_ID = "0195f6a0-0000-7000-8000-0000000000d2";

/** Valid EAN-13 of "Stumpenkerze rot" (active). */
export const EAN_KERZE = "4006381333931";
/** Valid EAN-13 of "Restposten Kerze" (deactivated). */
export const EAN_AUSLAUF = "4012345678901";
/** Valid EAN-13 that no article carries. */
export const EAN_UNBEKANNT = "9783161484100";

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;

export const cashier: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.pos.view",
    "pos.sell",
    "registers.view",
  ] as CurrentUser["permissions"],
};

export const manager: CurrentUser = {
  ...cashier,
  role: "Admin",
  permissions: [
    ...cashier.permissions,
    "sections.admin.view",
    "registers.manage",
  ] as CurrentUser["permissions"],
};

/**
 * jsdom has no matchMedia: report the layout breakpoint of the sales screen (`(min-width: 1024px)`) as `wide`,
 * every other query as not matching. Also installs the dialog stubs of `setViewport`.
 */
export function setLayout(wide: boolean) {
  setViewport(false);
  window.matchMedia = ((query: string) => ({
    matches: query === "(min-width: 1024px)" ? wide : false,
    media: query,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    onchange: null,
    dispatchEvent: () => false,
  })) as unknown as typeof window.matchMedia;
}

export const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

function Providers({ user, children }: { user: CurrentUser; children: ReactElement }) {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    logoutRedirect: vi.fn(),
  } as unknown as AuthClient;
  return (
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        {children}
      </SessionContext.Provider>
    </AuthContext.Provider>
  );
}

/** Renders a component that uses the session and the API client (no router needed). */
export function renderWithAuth(ui: ReactElement, user: CurrentUser = cashier) {
  return render(<Providers user={user}>{ui}</Providers>);
}

/** Renders the routes at `path` with a data router (needed by `useBlocker`); returns the router for location checks. */
export function renderRoutes(routes: RouteObject[], path: string, user: CurrentUser = cashier) {
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(
    <Providers user={user}>
      <RouterProvider router={router} />
    </Providers>,
  );
  return router;
}

// ------------------------------------------------------------------ fixtures

export const REGISTER_1: Register = {
  id: REGISTER_ID,
  name: "Kasse 1",
  location: { id: LOCATION_ID, name: "Laden", isActive: true },
  account: { id: ACCOUNT_ID, accountNumber: 2700, name: "Kassa", kind: "asset", isActive: true },
  receiptPrinter: null,
  etag: '"r1"',
  isActive: true,
  balance: 12.5,
  dayStatus: "open",
  openDayDate: "2026-11-14",
  openedAt: new Date(2026, 10, 14, 9, 15).toISOString(),
  fiscal: {
    status: "inOperation",
    startReceiptChecked: true,
    printerReady: true,
    receiptsNotPrinted: 0,
  },
};

export const REGISTER_2: Register = {
  ...REGISTER_1,
  id: REGISTER_2_ID,
  name: "Kasse 2",
  location: { id: LOCATION_ID, name: "Lager", isActive: true },
  etag: '"r2"',
  balance: 0,
  dayStatus: "closingMissing",
  openDayDate: "2026-11-13",
  openedAt: new Date(2026, 10, 13, 8, 0).toISOString(),
};

export const REGISTER_3: Register = {
  ...REGISTER_1,
  id: REGISTER_3_ID,
  name: "Kasse 3",
  isActive: false,
  etag: '"r3"',
  balance: 0,
  dayStatus: "none",
  openDayDate: null,
  openedAt: null,
};

const vendor = { id: VENDOR_ID, name: "Dekowelt", isActive: true };

/** The article as the scan lookup answers it (with the selling price the basket needs). */
export const KERZE: PosArticle = {
  id: KERZE_ID,
  name: "Stumpenkerze rot",
  manufacturerNumber: null,
  vendor,
  categoryDisplayName: "Kerzen",
  isActive: true,
  eans: [EAN_KERZE],
  mainEan: EAN_KERZE,
  stockTotal: 4,
  customerDiscountEligible: true,
  isCommission: false,
  sellingPrice: 9.9,
};

export const AUSLAUF: PosArticle = {
  ...KERZE,
  id: AUSLAUF_ID,
  name: "Restposten Kerze",
  isActive: false,
  eans: [EAN_AUSLAUF],
  mainEan: EAN_AUSLAUF,
  stockTotal: 0,
  sellingPrice: 3,
};

/** The search dialog's row of an article (the full article shape of `GET /api/articles`). */
const searchRow = (article: PosArticle) => ({
  id: article.id,
  name: article.name,
  manufacturerNumber: null,
  vendor,
  category: { id: CATEGORY_ID, displayName: "Kerzen", isActive: true },
  buyingPrice: 2.5,
  sellingPrice: article.sellingPrice,
  isActive: article.isActive,
  isCommission: article.isCommission,
  customerDiscountEligible: article.customerDiscountEligible,
  stockTotal: article.stockTotal,
  etag: '"a1"',
});

const searchPage = {
  items: [searchRow(KERZE), searchRow(AUSLAUF)],
  page: 1,
  pageSize: 50,
  pageCount: 1,
  matchCount: 2,
  totalCount: 2,
};

/** The lookup answer for a scanned input: the article for its EAN, otherwise a valid EAN without an article. */
export function lookupFor(input: string): LookupResult {
  if (input === EAN_KERZE) return { kind: "ean", match: KERZE };
  if (input === EAN_AUSLAUF) return { kind: "ean", match: AUSLAUF };
  return { kind: "ean" };
}

/** The sale answer of the server for a body (201); `number` is the next number of the register. */
export function saleAnswer(body: SaleInput, number = 2) {
  return {
    id: body.id,
    number,
    kind: "sale",
    amount: 9.9,
    balanceAfter: 22.4,
    register: { id: REGISTER_ID, name: "Kasse 1" },
    businessDay: "2026-11-14",
    given: body.given,
    change: body.given === null ? null : Number((Number(body.given) - 9.9).toFixed(2)),
  };
}

// ------------------------------------------------------------------ fake API

export interface PosServerOptions {
  registers?: Register[];
  /** Answers `POST …/sales`; the default records the sale with number 2. */
  sale?: (body: SaleInput) => Response | Promise<Response>;
  /** Answers `GET …/receipt-prints/{printId}`; without it the endpoint answers 404. */
  receiptPrint?: (printId: string) => Response | Promise<Response>;
  /** Answers `POST …/transactions/{id}/receipt-prints` (body `{ printId }`); without it 404. */
  printReceipt?: (transactionId: string, printId: string) => Response | Promise<Response>;
  /** Answers `GET …/transactions/{id}/receipt` (the PNG); without it 404. */
  receiptImage?: (transactionId: string) => Response | Promise<Response>;
}

/**
 * Stubs `fetch` with the point-of-sale endpoints: registers, the article lookup, the article search of the dialog
 * (two rows, one deactivated), empty reference lists and the sale endpoint. Returns the mock for call checks.
 */
export function servePos({
  registers = [REGISTER_1],
  sale,
  receiptPrint,
  printReceipt,
  receiptImage,
}: PosServerOptions = {}) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const parsed = new URL(url, "http://localhost");
    const path = parsed.pathname;
    if (method === "GET" && path === "/api/registers") return Promise.resolve(json(200, registers));
    if (method === "GET" && path.startsWith("/api/registers/")) {
      const id = decodeURIComponent(path.slice("/api/registers/".length));
      const found = registers.find((register) => register.id === id);
      return Promise.resolve(found ? json(200, found) : new Response(null, { status: 404 }));
    }
    if (method === "GET" && path === "/api/articles/lookup")
      return Promise.resolve(json(200, lookupFor(parsed.searchParams.get("input") ?? "")));
    if (method === "GET" && path === "/api/articles") return Promise.resolve(json(200, searchPage));
    if (
      method === "GET" &&
      ["/api/vendors", "/api/categories", "/api/stock-locations"].includes(path)
    )
      return Promise.resolve(json(200, []));
    const printMatch = /\/receipt-prints\/([^/]+)$/.exec(path);
    if (method === "GET" && printMatch && receiptPrint)
      return Promise.resolve(receiptPrint(decodeURIComponent(printMatch[1] ?? "")));
    const transactionMatch = /\/transactions\/([^/]+)\/(receipt-prints|receipt)$/.exec(path);
    if (method === "POST" && transactionMatch?.[2] === "receipt-prints" && printReceipt) {
      const body = JSON.parse(String(init?.body)) as { printId: string };
      return Promise.resolve(
        printReceipt(decodeURIComponent(transactionMatch[1] ?? ""), body.printId),
      );
    }
    if (method === "GET" && transactionMatch?.[2] === "receipt" && receiptImage)
      return Promise.resolve(receiptImage(decodeURIComponent(transactionMatch[1] ?? "")));
    if (method === "POST" && path.endsWith("/sales")) {
      const body = JSON.parse(String(init?.body)) as SaleInput;
      return Promise.resolve(sale ? sale(body) : json(201, saleAnswer(body)));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

/** The sale bodies sent so far, in order. */
export function saleRequests(fetchMock: ReturnType<typeof servePos>): SaleInput[] {
  return fetchMock.mock.calls
    .filter(([url, init]) => String(url).endsWith("/sales") && init?.method === "POST")
    .map(([, init]) => JSON.parse(String(init?.body)) as SaleInput);
}

/** A receipt print answer (`ReceiptPrintResult`); `outcome` defaults to a sent original. */
export function printResult(over: Record<string, unknown> = {}) {
  return {
    outcome: "sent",
    reason: null,
    variant: "original",
    fiscal: { status: "signed", receiptNumber: "KASSE1-7", cashBoxIdentification: "KASSE1" },
    ...over,
  };
}
