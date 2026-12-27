// Shared helpers of the day closing unit tests (feature 010, US2): the overview of an open day, closings, and a fake API
// for the closing endpoints (`/api/pos/registers/{id}/closings`, `…/reopen`, the overview and the register).
// Contract: specs/010-pos-checkout/contracts/openapi.yaml (`closeDay`, `listDayClosings`, `reopenDay`) and ui-routes.md
// "Day closing" / "Closings list".

import { vi } from "vitest";
import type {
  DayClosingInput,
  DayFigures,
  Register,
  RegisterOverview,
} from "../../../src/sections/pos/types";
import type { ClosingListItem, ClosingListPage } from "../../../src/sections/pos/useClosingsApi";
import { REGISTER_1, REGISTER_ID, json } from "./posTestUtils";

/** The business day the tests run on ("today" for the closings list). */
export const TODAY = "2026-11-14";
export const YESTERDAY = "2026-11-13";
export const CLOSING_ID = "0195f6a0-0000-7000-8000-0000000000f1";
export const OLDER_CLOSING_ID = "0195f6a0-0000-7000-8000-0000000000f2";

/** Figures of a day whose balance (the target, "Soll-Bestand") is `balance`; the last number is `lastNumber`. */
export function figuresOf(balance: number, lastNumber: number): DayFigures {
  return {
    openingBalance: 100,
    salesCount: 2,
    grossTurnover: 65.6,
    salesGross: 65.6,
    cancellationsGross: 0,
    clearingTotal: null,
    returnsTotal: 0,
    cancellationsCount: 0,
    cancellationsTotal: 0,
    discountsTotal: 0,
    taxTotals: [{ taxRate: 20, gross: 65.6, net: 54.67, tax: 10.93 }],
    deposits: 0,
    withdrawals: 0,
    expectedBalance: balance,
    lastNumber,
    // Card figures (feature 013): no card payment on this day, so the cash turnover is the whole gross turnover.
    cashTurnover: 65.6,
    cardTurnover: 0,
    cardCount: 0,
    paymentMethods: [],
    cardPayments: [],
  };
}

export interface OverviewOptions {
  /** The balance = target of the count ("Soll-Bestand"). */
  balance?: number;
  lastNumber?: number;
  /** The register's day status; `open` is the default. */
  dayStatus?: Register["dayStatus"];
  /** The overview's day: its date and status. */
  date?: string;
  dayState?: "open" | "closed";
  /** Whether "Tag wieder öffnen" is allowed for the day (the server decides, see `RegisterOverviewDay.canReopen`). */
  canReopen?: boolean;
  closingId?: string | null;
}

/** The overview of the register's open (or latest) day, as `GET …/overview` answers it. */
export function overviewOf({
  balance = 165.6,
  lastNumber = 4,
  dayStatus = "open",
  date = TODAY,
  dayState = "open",
  canReopen = false,
  closingId = null,
}: OverviewOptions = {}): RegisterOverview {
  return {
    register: { ...REGISTER_1, balance, dayStatus },
    balance,
    dayStatus,
    day: {
      date,
      status: dayState,
      figures: figuresOf(balance, lastNumber),
      closingId,
      canReopen,
    },
    transactions: [],
    page: 1,
    totalCount: 0,
  };
}

/**
 * A closing of a day, counted at `counted` (default: the target of the day). `canReopen` is the server's flag (only the
 * latest, not yet reopened closing of today's business day); the default is no.
 */
export function closingOf(patch: Partial<ClosingListItem> = {}): ClosingListItem {
  return {
    id: CLOSING_ID,
    date: TODAY,
    counted: 165.6,
    expected: 165.6,
    lastNumber: 4,
    figures: figuresOf(165.6, 4),
    closedAt: new Date(2026, 10, 14, 17, 45).toISOString(),
    closedBy: "Erika Muster",
    reopenedAt: null,
    reopenedBy: null,
    canReopen: false,
    ...patch,
  };
}

export function closingPageOf(items: ClosingListItem[]): ClosingListPage {
  return { items, page: 1, totalCount: items.length };
}

export interface ClosingServer {
  registers: Register[];
  /** Answers of `GET …/overview` in order; the last one repeats. */
  overviews: RegisterOverview[];
  /** Answers `POST …/closings`; the default closes with 201 and the closing of the body. */
  close?: (body: DayClosingInput) => Response | Promise<Response>;
  /** The closings of `GET …/closings`. */
  closings?: ClosingListItem[];
  /** Answers `POST …/closings/{id}/reopen`; the default answers 200 with the reopened closing. */
  reopen?: (closingId: string) => Response | Promise<Response>;
}

/**
 * Stubs `fetch` with the closing endpoints of one register. Unknown requests answer 404. Returns the mock for the call
 * checks (`closeRequests`, `reopenRequests`).
 */
export function serveClosing({
  registers = [REGISTER_1],
  overviews = [overviewOf()],
  close,
  closings = [],
  reopen,
}: Partial<ClosingServer> = {}) {
  let overviewCalls = 0;
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = new URL(url, "http://localhost").pathname;
    const registerPath = `/api/pos/registers/${REGISTER_ID}`;
    if (method === "GET" && path === "/api/registers") return Promise.resolve(json(200, registers));
    if (method === "GET" && path.startsWith("/api/registers/")) {
      const id = decodeURIComponent(path.slice("/api/registers/".length));
      const found = registers.find((register) => register.id === id);
      return Promise.resolve(found ? json(200, found) : new Response(null, { status: 404 }));
    }
    if (method === "GET" && path === `${registerPath}/overview`) {
      // The day screen asks twice per load: `group=receipts` (counted as one load) and `group=cashMovements` (same answer).
      const group = new URL(url, "http://localhost").searchParams.get("group");
      const index = Math.min(
        group === "cashMovements" ? Math.max(overviewCalls - 1, 0) : overviewCalls,
        overviews.length - 1,
      );
      const answer = overviews[index];
      if (group !== "cashMovements") overviewCalls += 1;
      if (!answer) return Promise.resolve(new Response(null, { status: 404 }));
      const kinds =
        group === "cashMovements"
          ? ["deposit", "withdrawal"]
          : group === "receipts"
            ? ["sale", "cancellation"]
            : null;
      const transactions = kinds
        ? answer.transactions.filter((item) => kinds.includes(item.kind))
        : answer.transactions;
      return Promise.resolve(
        json(200, { ...answer, transactions, totalCount: transactions.length }),
      );
    }
    if (method === "POST" && path === `${registerPath}/closings`) {
      const body = JSON.parse(String(init?.body)) as DayClosingInput;
      if (close) return Promise.resolve(close(body));
      return Promise.resolve(
        json(201, closingOf({ counted: body.counted, expected: body.counted })),
      );
    }
    if (method === "GET" && path === `${registerPath}/closings`) {
      return Promise.resolve(json(200, closingPageOf(closings)));
    }
    const reopenMatch = new RegExp(`^${registerPath}/closings/([^/]+)/reopen$`).exec(path);
    if (method === "POST" && reopenMatch) {
      const closingId = decodeURIComponent(reopenMatch[1] ?? "");
      if (reopen) return Promise.resolve(reopen(closingId));
      return Promise.resolve(
        json(
          200,
          closingOf({
            id: closingId,
            reopenedAt: new Date().toISOString(),
            reopenedBy: "Erika Muster",
            canReopen: false,
          }),
        ),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

/** The bodies of the closing POSTs sent so far, in order. */
export function closeRequests(fetchMock: ReturnType<typeof serveClosing>): DayClosingInput[] {
  return fetchMock.mock.calls
    .filter(([url, init]) => String(url).endsWith("/closings") && init?.method === "POST")
    .map(([, init]) => JSON.parse(String(init?.body)) as DayClosingInput);
}

/** The closing ids the reopen POSTs were sent for, in order. */
export function reopenRequests(fetchMock: ReturnType<typeof serveClosing>): string[] {
  return fetchMock.mock.calls
    .map(([url, init]) => ({
      path: new URL(String(url), "http://localhost").pathname,
      method: init?.method,
    }))
    .filter(({ path, method }) => method === "POST" && path.endsWith("/reopen"))
    .map(({ path }) => path.split("/")[path.split("/").length - 2] ?? "");
}

/** The number a counted-amount field shows ("165,60 €" or "165,60") as a number. */
export function amountOf(text: string): number {
  return Number(text.replace(/[^\d,-]/g, "").replace(",", "."));
}

/** The review is the first step of the day screen; "Tag abschließen" there leads to the count. */
export async function goToCount(user: { click: (element: Element) => Promise<void> }) {
  const { screen } = await import("@testing-library/react");
  await user.click(await screen.findByRole("button", { name: "Tag abschließen" }));
}
