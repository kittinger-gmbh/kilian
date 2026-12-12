// Shared helpers of the card payment unit tests (feature 013, US1): fixtures of the terminal and the card payment and a fake
// server for `GET …/card-terminal`, `GET|POST …/card-payment`, on top of the point-of-sale fake of `posTestUtils`.
// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step", research R4, R5, R8.
import { act } from "@testing-library/react";
import { vi } from "vitest";
import type { components } from "../../../src/api/schema";
import { json, servePos, type PosServerOptions, KERZE_ID, REGISTER_ID } from "./posTestUtils";

type Schemas = components["schemas"];
export type CardPayment = Schemas["CardPayment"];
export type CardPaymentStart = Schemas["CardPaymentStart"];
export type CardTerminalSummary = Schemas["CardTerminalSummary"];
export type CardTerminalStatus = Schemas["CardTerminalStatus"];

export const TERMINAL_ID = "0195f6a0-0000-7000-8000-0000000000f1";
export const PAYMENT_ID = "0195f6a0-0000-7000-8000-0000000000e1";
export const CARD_SALE_ID = "0195f6a0-0000-7000-8000-0000000000e2";
export const TERMINAL_NAME = "Terminal Laden";

export const terminal = (status: CardTerminalStatus = "online"): CardTerminalSummary => ({
  id: TERMINAL_ID,
  name: TERMINAL_NAME,
  status,
});

/** A card payment as the server answers it: active and waiting for the card, 9,90 € without a cash part. */
export function cardPayment(over: Partial<CardPayment> = {}): CardPayment {
  return {
    id: PAYMENT_ID,
    saleId: CARD_SALE_ID,
    status: "running",
    active: true,
    progress: "waitingForCard",
    total: 9.9,
    cashPart: 0,
    amount: 9.9,
    terminal: { id: TERMINAL_ID, name: TERMINAL_NAME },
    startedAt: "2026-11-14T10:00:00Z",
    deadline: "2026-11-14T10:01:00Z",
    abortRequested: false,
    failureCode: null,
    ...over,
  };
}

/** The basket of `cardPayment()` as the stored sale request. */
export const storedSale = (id = CARD_SALE_ID) => ({
  id,
  lines: [
    {
      articleId: KERZE_ID,
      count: 1,
      unitPrice: 9.9,
      lineDiscount: 0,
      ean: "4006381333931",
    },
  ],
  discount: null,
  paymentMethod: "card",
  given: null,
});

/** The sale recorded after a successful card payment (`CardPayment.sale` once settled). */
export const settledSale = (number = 7) =>
  ({
    id: CARD_SALE_ID,
    number,
    kind: "sale",
    amount: 9.9,
    balanceAfter: 12.5,
    register: { id: REGISTER_ID, name: "Kasse 1" },
    businessDay: "2026-11-14",
    paymentMethod: "card",
  }) as unknown as CardPayment["sale"];

export interface CardServer {
  /** What `GET …/card-terminal` answers. */
  terminal: CardTerminalSummary | null;
  /** What `GET …/card-payment` answers (204 when null). */
  current: CardPayment | null;
  /** The `ETag` header of that answer. */
  etag: string;
  /** The bodies of `POST …/card-payment`. */
  starts: CardPaymentStart[];
  /** Answers the start; the default is 201 with a running payment of the sent sale. */
  startAnswer: (body: CardPaymentStart) => Response | Promise<Response>;
  /** The `If-Match` of every `DELETE …/card-payment` (null when missing); the answer comes once it matches `etag`. */
  aborts: (string | null)[];
  /** The `If-Match` of every `POST …/resolve`; the answer comes once it matches `etag`. */
  resolves: (string | null)[];
  /** Answers an abort whose ETag matched; the default is 202 with `abortRequested`, 409 `noCardPayment` without an active payment. */
  abortAnswer: () => Response | Promise<Response>;
  /** Answers a resolve whose ETag matched; the default is 200 with a `resolvedFailed` payment. */
  resolveAnswer: () => Response | Promise<Response>;
  /** Answers `GET /api/customers/{id}` (the customer of a restored sale); the default is 404. */
  customerRead: (id: string) => Response | Promise<Response>;
  /** The ids of every `GET /api/customers/{id}` call so far. */
  customerReads: string[];
}

/** Without `If-Match` 428, with a stale one 412 (no answer body), otherwise the answer of the endpoint. */
function answerConditional(
  ifMatch: string | null,
  etag: string,
  answer: () => Response | Promise<Response>,
): Response | Promise<Response> {
  if (ifMatch === null) return new Response(null, { status: 428 });
  if (ifMatch !== etag) return new Response(null, { status: 412 });
  return answer();
}

/** Stubs `fetch` with the point-of-sale endpoints and the card endpoints; returns the mutable server state and the mock. */
export function serveCard(
  options: PosServerOptions & {
    terminal?: CardTerminalSummary | null;
    current?: CardPayment | null;
  } = {},
) {
  const { terminal: initialTerminal = terminal(), current = null, ...pos } = options;
  const base = servePos(pos);
  const server: CardServer = {
    terminal: initialTerminal,
    current,
    etag: '"p1"',
    starts: [],
    startAnswer: (body) => {
      const payment = cardPayment({ sale: body.sale });
      server.current = payment;
      return new Response(JSON.stringify(payment), {
        status: 201,
        headers: { "Content-Type": "application/json", ETag: server.etag },
      });
    },
    aborts: [],
    resolves: [],
    abortAnswer: () => {
      if (server.current === null || !server.current.active) {
        return json(409, { code: "noCardPayment" });
      }
      server.current = { ...server.current, abortRequested: true };
      return json(202, server.current);
    },
    customerRead: () => json(404, { status: 404, code: "notFound" }),
    customerReads: [],
    resolveAnswer: () => {
      server.current = cardPayment({
        status: "resolvedFailed",
        failureCode: "resolvedFailed",
        active: false,
        progress: null,
      });
      return json(200, server.current);
    },
  };
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = new URL(url, "http://localhost").pathname;
    if (method === "GET" && path === `/api/articles/${KERZE_ID}`) {
      return Promise.resolve(json(200, { id: KERZE_ID, name: "Stumpenkerze rot" }));
    }
    if (method === "GET" && path.startsWith("/api/customers/")) {
      const id = decodeURIComponent(path.slice("/api/customers/".length));
      server.customerReads.push(id);
      return Promise.resolve(server.customerRead(id));
    }
    if (method === "GET" && path.endsWith("/card-terminal")) {
      return Promise.resolve(json(200, { terminal: server.terminal }));
    }
    if (method === "GET" && path.endsWith("/card-payment")) {
      return Promise.resolve(
        server.current === null
          ? new Response(null, { status: 204 })
          : new Response(JSON.stringify(server.current), {
              status: 200,
              headers: { "Content-Type": "application/json", ETag: server.etag },
            }),
      );
    }
    const ifMatch = (init?.headers as Record<string, string> | undefined)?.["If-Match"] ?? null;
    if (method === "DELETE" && path.endsWith("/card-payment")) {
      server.aborts.push(ifMatch);
      return Promise.resolve(answerConditional(ifMatch, server.etag, server.abortAnswer));
    }
    if (method === "POST" && path.endsWith("/resolve")) {
      server.resolves.push(ifMatch);
      return Promise.resolve(answerConditional(ifMatch, server.etag, server.resolveAnswer));
    }
    if (method === "POST" && path.endsWith("/card-payment")) {
      const body = JSON.parse(String(init?.body)) as CardPaymentStart;
      server.starts.push(body);
      return Promise.resolve(server.startAnswer(body));
    }
    return (base as unknown as (u: string, i?: RequestInit) => Promise<Response>)(url, init);
  });
  vi.stubGlobal("fetch", fetchMock);
  return { server, fetchMock };
}

/** The number of `GET …/card-payment` calls so far. */
export const paymentPolls = (fetchMock: ReturnType<typeof serveCard>["fetchMock"]) =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url).endsWith("/card-payment") && (init?.method ?? "GET") === "GET",
  ).length;

/** The number of `GET …/card-terminal` calls so far. */
export const terminalPolls = (fetchMock: ReturnType<typeof serveCard>["fetchMock"]) =>
  fetchMock.mock.calls.filter(([url]) => String(url).endsWith("/card-terminal")).length;

/** Lets pending promises (token, fetch, json) settle under fake timers. */
export const settle = () => act(async () => vi.advanceTimersByTimeAsync(0));
/** Advances the fake clock and lets the promises settle. */
export const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
