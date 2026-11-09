// Red until T035 (research R10). API the implementation (frontend/src/sections/inventory/useScanQueue.ts) must provide:
//
//   export function useScanQueue(options: {
//     runId: string;
//     onResult(result: ScanResult): void; // once per scan the server answered (201, 200, 409, 422)
//     onFailure(input: string): void;     // once per scan whose requests all failed with a network error
//   }): { enqueue(input: string): void; pending: number };
//
//   export type ScanResult =
//     | { kind: "saved"; input: string; entryId: string; entry: InventoryEntrySaved }
//     | { kind: "refused"; input: string; entryId: string; code: string };
//
// enqueue() returns at once (the field clears without waiting). Each enqueue gets its own entryId from
// crypto.randomUUID() and is sent as POST /api/inventory-runs/{runId}/scans with the body { entryId, ean: input }.
// One request is in flight at a time, in input order. A network failure (fetch rejects) retries the same entryId
// up to 3 times, that is 4 attempts in all, then reports onFailure and goes on with the next scan. `pending` counts
// the scans not answered yet, the one in flight included.

import { act, renderHook } from "@testing-library/react";
import type { AccountInfo } from "@azure/msal-browser";
import { createElement, type ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { useScanQueue } from "../../../src/sections/inventory/useScanQueue";

const RUN = "7d1f0c9e-3b2a-4c5d-8e9f-0a1b2c3d4e5f";
const EAN_A = "4006381333931";
const EAN_B = "4006381333948";
const EAN_C = "4006381333955";
const ENDPOINT = `/api/inventory-runs/${RUN}/scans`;

interface Call {
  url: string;
  body: { entryId: string; ean: string };
  resolve: (response: Response) => void;
  reject: (error: unknown) => void;
  done: boolean;
}

const account = { homeAccountId: "h", localAccountId: "l", name: "Ben Nutzer" } as AccountInfo;
const auth = {
  client: {
    acquireTokenSilent: () => Promise.resolve({ accessToken: "tok" }),
    loginRedirect: () => Promise.resolve(),
  } as unknown as AuthClient,
  account,
  scopes: [],
  onSessionExpired: () => {},
};

function Wrapper({ children }: { children: ReactNode }) {
  return createElement(AuthContext.Provider, { value: auth }, children);
}

const fetchMock = vi.fn();
let calls: Call[];
let onResult: Mock;
let onFailure: Mock;

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

const saved = (entryId: string) => ({
  id: entryId,
  article: { id: "article-1", name: "Kaffeebohnen", isActive: true, eans: [] },
  vendor: { id: "vendor-1", name: "Müller Großhandel" },
  buyingPrice: 3.98,
  valuation: 3.98,
  isValuationAdjusted: false,
  quantity: 1,
  created: { at: "2026-11-07T09:00:00Z", by: "Ben Nutzer" },
  lastChanged: { at: "2026-11-07T09:00:00Z", by: "Ben Nutzer" },
  etag: '"e-1"',
  revaluedCount: 0,
});

/** Lets fake timers (retry delays) run and the pending promises settle. */
function settle() {
  return act(async () => {
    await vi.runAllTimersAsync();
  });
}

function setup() {
  return renderHook(() => useScanQueue({ runId: RUN, onResult, onFailure }), {
    wrapper: Wrapper,
  });
}

/** The oldest request that still waits for the server. */
function waiting(): Call {
  const call = calls.find((c) => !c.done);
  if (!call) throw new Error("no request is waiting for the server");
  call.done = true;
  return call;
}

/** Answers the oldest waiting request with a status and body. */
async function reply(status: number, body: unknown) {
  const call = waiting();
  await act(async () => {
    call.resolve(json(status, body));
  });
  await settle();
}

/** Fails the oldest waiting request as a lost connection. */
async function fail() {
  const call = waiting();
  await act(async () => {
    call.reject(new TypeError("Failed to fetch"));
  });
  await settle();
}

beforeEach(() => {
  vi.useFakeTimers();
  calls = [];
  onResult = vi.fn();
  onFailure = vi.fn();
  fetchMock.mockImplementation((url: string, init: RequestInit) => {
    return new Promise<Response>((resolve, reject) => {
      calls.push({
        url,
        body: JSON.parse(init.body as string) as Call["body"],
        resolve,
        reject,
        done: false,
      });
    });
  });
  vi.stubGlobal("fetch", fetchMock);
  let counter = 0;
  vi.spyOn(crypto, "randomUUID").mockImplementation(
    () => `00000000-0000-4000-8000-${String(++counter).padStart(12, "0")}`,
  );
});

afterEach(() => {
  vi.useRealTimers();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("useScanQueue", () => {
  it("sends one scan at a time, in input order", async () => {
    const { result } = setup();
    act(() => {
      result.current.enqueue(EAN_A);
      result.current.enqueue(EAN_B);
      result.current.enqueue(EAN_C);
    });
    await settle();

    expect(calls).toHaveLength(1);
    expect(calls[0]!.url).toBe(ENDPOINT);
    expect(calls[0]!.body.ean).toBe(EAN_A);

    await reply(201, saved(calls[0]!.body.entryId));
    expect(calls).toHaveLength(2);
    expect(calls[1]!.body.ean).toBe(EAN_B);

    await reply(201, saved(calls[1]!.body.entryId));
    await reply(201, saved(calls[2]!.body.entryId));
    expect(calls.map((c) => c.body.ean)).toEqual([EAN_A, EAN_B, EAN_C]);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it("returns from enqueue at once and counts the scans that are not answered yet", async () => {
    const { result } = setup();
    act(() => {
      result.current.enqueue(EAN_A);
      result.current.enqueue(EAN_B);
    });
    expect(result.current.pending).toBe(2);

    await settle();
    await reply(201, saved(calls[0]!.body.entryId));
    expect(result.current.pending).toBe(1);

    await reply(201, saved(calls[1]!.body.entryId));
    expect(result.current.pending).toBe(0);
  });

  it("gives every scan its own client id from crypto.randomUUID and sends it as entryId", async () => {
    const { result } = setup();
    act(() => {
      result.current.enqueue(EAN_A);
      result.current.enqueue(EAN_B);
    });
    await settle();
    await reply(201, saved(calls[0]!.body.entryId));
    await reply(201, saved(calls[1]!.body.entryId));

    expect(crypto.randomUUID).toHaveBeenCalledTimes(2);
    expect(calls[0]!.body.entryId).toBe("00000000-0000-4000-8000-000000000001");
    expect(calls[1]!.body.entryId).toBe("00000000-0000-4000-8000-000000000002");
  });

  it("calls onResult once with the saved entry for a 201 and no failure callback", async () => {
    const { result } = setup();
    act(() => result.current.enqueue(EAN_A));
    await settle();
    const body = saved(calls[0]!.body.entryId);
    await reply(201, body);

    expect(onResult).toHaveBeenCalledTimes(1);
    expect(onResult).toHaveBeenCalledWith({
      kind: "saved",
      input: EAN_A,
      entryId: body.id,
      entry: body,
    });
    expect(onFailure).not.toHaveBeenCalled();
  });

  it("reports a refusal (422 noArticle) as a result and goes on with the next scan", async () => {
    const { result } = setup();
    act(() => {
      result.current.enqueue(EAN_A);
      result.current.enqueue(EAN_B);
    });
    await settle();
    await reply(422, { status: 422, code: "noArticle", ean: EAN_A, traceId: "t" });

    expect(onResult).toHaveBeenCalledTimes(1);
    expect(onResult).toHaveBeenCalledWith(
      expect.objectContaining({ kind: "refused", input: EAN_A, code: "noArticle" }),
    );
    expect(onFailure).not.toHaveBeenCalled();
    expect(calls).toHaveLength(2);
    expect(calls[1]!.body.ean).toBe(EAN_B);
  });

  it("calls the done callback of a scan with whether it was saved", async () => {
    const done = vi.fn();
    const { result } = renderHook(() => useScanQueue({ runId: RUN, onResult, onFailure }), {
      wrapper: Wrapper,
    });
    fetchMock.mockImplementation(
      async () =>
        new Response(JSON.stringify({ status: 422, code: "noArticle" }), {
          status: 422,
          headers: { "Content-Type": "application/json" },
        }),
    );
    await act(async () => {
      result.current.enqueue(EAN_A, done);
    });
    await vi.waitFor(() => expect(done).toHaveBeenCalledWith(false));
  });

  it("reports a closed run (409 notOpen) as a refusal result", async () => {
    const { result } = setup();
    act(() => result.current.enqueue(EAN_A));
    await settle();
    await reply(409, { status: 409, code: "notOpen", traceId: "t" });

    expect(onResult).toHaveBeenCalledTimes(1);
    expect(onResult).toHaveBeenCalledWith(
      expect.objectContaining({ kind: "refused", input: EAN_A, code: "notOpen" }),
    );
    expect(onFailure).not.toHaveBeenCalled();
  });

  it("retries a network failure with the same entryId up to three times, then reports it and continues", async () => {
    const { result } = setup();
    act(() => {
      result.current.enqueue(EAN_A);
      result.current.enqueue(EAN_B);
    });
    await settle();

    await fail();
    await fail();
    await fail();
    await fail();

    // One attempt and three retries for the first scan, all with the same client id and the same EAN.
    expect(calls.slice(0, 4).map((c) => c.body.entryId)).toEqual(
      Array(4).fill(calls[0]!.body.entryId),
    );
    expect(calls.slice(0, 4).map((c) => c.body.ean)).toEqual(Array(4).fill(EAN_A));
    expect(onFailure).toHaveBeenCalledTimes(1);
    expect(onFailure).toHaveBeenCalledWith(EAN_A);
    expect(onResult).not.toHaveBeenCalled();

    // The queue goes on with the next scan, with its own client id.
    expect(calls).toHaveLength(5);
    expect(calls[4]!.body.ean).toBe(EAN_B);
    expect(calls[4]!.body.entryId).not.toBe(calls[0]!.body.entryId);

    await reply(201, saved(calls[4]!.body.entryId));
    expect(onResult).toHaveBeenCalledTimes(1);
    expect(onFailure).toHaveBeenCalledTimes(1);
    expect(result.current.pending).toBe(0);
  });

  it("reports a retry that succeeds as one saved result and no failure", async () => {
    const { result } = setup();
    act(() => result.current.enqueue(EAN_A));
    await settle();
    await fail();

    expect(calls).toHaveLength(2);
    expect(calls[1]!.body.entryId).toBe(calls[0]!.body.entryId);

    await reply(200, saved(calls[1]!.body.entryId));
    expect(onResult).toHaveBeenCalledTimes(1);
    expect(onResult).toHaveBeenCalledWith(expect.objectContaining({ kind: "saved", input: EAN_A }));
    expect(onFailure).not.toHaveBeenCalled();
  });
});
