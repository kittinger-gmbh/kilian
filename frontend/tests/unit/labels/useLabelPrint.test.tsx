import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useLabelPrint } from "../../../src/sections/labels/useLabelPrint";
import { json } from "../detailsTestUtils";
import { AuthWrapper } from "./labelTestUtils";

// Contract (specs/006-label-printing/contracts/ui-routes.md and openapi.yaml, POST /api/label-prints):
//   - `print(items)` sends one request with a fresh `jobId` (UUID) per call;
//   - a second call while one runs is ignored (FR-015), no second request;
//   - outcomes: 200 `sent` / `failed` (with `reason`) / `unknown`; 409 `noEan` (with `articleId`);
//     network error or 5xx → `error`; the entered items are kept on failure.
// The hook resolves `{ status, ... }`: status is one of sent | failed | unknown | noEan | error.

const ARTICLE_A = "0195f6a0-0000-7000-8000-000000000001";
const ARTICLE_B = "0195f6a0-0000-7000-8000-000000000002";
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const PRINTER = "0195f6a0-0000-7000-8000-0000000000a1";
const items = [
  { articleId: ARTICLE_A, count: 2 },
  { articleId: ARTICLE_B, count: 1 },
];
const SENT = { outcome: "sent", articleCount: 2, labelCount: 3 };

const fetchMock = vi.fn();
const postCalls = () => fetchMock.mock.calls.filter(([url]) => url === "/api/label-prints");
const bodyOf = (call: unknown[]) => JSON.parse((call[1] as RequestInit).body as string);

function renderPrint() {
  return renderHook(() => useLabelPrint(), { wrapper: AuthWrapper });
}

describe("useLabelPrint", () => {
  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("creates one jobId per call and posts the items", async () => {
    fetchMock.mockResolvedValue(json(200, SENT));
    const { result } = renderPrint();

    await act(async () => {
      await result.current.print(items, PRINTER);
    });
    await act(async () => {
      await result.current.print(items, PRINTER);
    });

    const [first, second] = postCalls();
    expect(first && second).toBeTruthy();
    const firstBody = bodyOf(first!);
    const secondBody = bodyOf(second!);
    expect(firstBody.jobId).toMatch(UUID);
    expect(secondBody.jobId).toMatch(UUID);
    expect(firstBody.jobId).not.toBe(secondBody.jobId);
    expect(firstBody.items).toEqual(items);
    expect(firstBody.printerId).toBe(PRINTER);
    expect((first![1] as RequestInit).method).toBe("POST");
  });

  it("ignores a second call while one is running (FR-015)", async () => {
    let release!: (response: Response) => void;
    fetchMock.mockReturnValueOnce(new Promise<Response>((resolve) => (release = resolve)));
    const { result } = renderPrint();

    await act(async () => {
      void result.current.print(items, PRINTER);
      await result.current.print(items, PRINTER);
    });

    expect(postCalls()).toHaveLength(1);
    expect(result.current.busy).toBe(true);

    await act(async () => {
      release(json(200, SENT));
    });
    expect(result.current.busy).toBe(false);
  });

  it.each([
    [
      "sent",
      () => fetchMock.mockResolvedValueOnce(json(200, SENT)),
      { status: "sent", labelCount: 3 },
    ],
    [
      "failed with the printer reason",
      () =>
        fetchMock.mockResolvedValueOnce(
          json(200, {
            outcome: "failed",
            reason: "printerOffline",
            articleCount: 1,
            labelCount: 2,
          }),
        ),
      { status: "failed", reason: "printerOffline" },
    ],
    [
      "failed with paper out",
      () =>
        fetchMock.mockResolvedValueOnce(
          json(200, { outcome: "failed", reason: "paperOut", articleCount: 1, labelCount: 2 }),
        ),
      { status: "failed", reason: "paperOut" },
    ],
    [
      "unknown",
      () =>
        fetchMock.mockResolvedValueOnce(
          json(200, { outcome: "unknown", articleCount: 1, labelCount: 2 }),
        ),
      { status: "unknown" },
    ],
    [
      "409 noEan with the article",
      () =>
        fetchMock.mockResolvedValueOnce(
          json(409, { status: 409, code: "noEan", articleId: ARTICLE_B }),
        ),
      { status: "noEan", articleId: ARTICLE_B },
    ],
    [
      "404 printerNotFound",
      () => fetchMock.mockResolvedValueOnce(json(404, { status: 404, code: "printerNotFound" })),
      { status: "printerNotFound" },
    ],
    [
      "404 articleNotFound",
      () => fetchMock.mockResolvedValueOnce(json(404, { status: 404, code: "articleNotFound" })),
      { status: "error" },
    ],
    [
      "409 notLabelPrinter",
      () => fetchMock.mockResolvedValueOnce(json(409, { status: 409, code: "notLabelPrinter" })),
      { status: "notLabelPrinter" },
    ],
    [
      "409 printerUnavailable with the printer status",
      () =>
        fetchMock.mockResolvedValueOnce(
          json(409, { code: "printerUnavailable", printerStatus: "noLabels" }),
        ),
      { status: "printerUnavailable", printerStatus: "noLabels" },
    ],
    [
      "5xx",
      () => fetchMock.mockResolvedValueOnce(json(500, { status: 500, title: "Fehler" })),
      { status: "error" },
    ],
    [
      "network error",
      () => fetchMock.mockRejectedValueOnce(new TypeError("Failed to fetch")),
      { status: "error" },
    ],
  ])("maps %s", async (_name, respond, expected) => {
    respond();
    const { result } = renderPrint();

    let outcome: unknown;
    await act(async () => {
      outcome = await result.current.print(items, PRINTER);
    });

    expect(outcome).toMatchObject(expected);
  });

  it("keeps the entered items on failure and sends the same items again", async () => {
    fetchMock.mockResolvedValueOnce(
      json(200, { outcome: "failed", reason: "printerError", articleCount: 2, labelCount: 3 }),
    );
    fetchMock.mockResolvedValueOnce(json(200, SENT));
    const { result } = renderPrint();

    await act(async () => {
      await result.current.print(items, PRINTER);
    });
    expect(items).toEqual([
      { articleId: ARTICLE_A, count: 2 },
      { articleId: ARTICLE_B, count: 1 },
    ]);

    await act(async () => {
      await result.current.print(items, PRINTER);
    });

    const [, retry] = postCalls();
    expect(bodyOf(retry!).items).toEqual(items);
  });
});
