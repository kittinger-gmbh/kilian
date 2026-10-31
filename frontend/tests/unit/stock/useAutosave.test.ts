import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import type { ApiClient } from "../../../src/api/client";
import { NetworkError } from "../../../src/api/client";
import { useAutosave, type AutosaveOptions } from "../../../src/sections/stock/useAutosave";

// Contract (research R4, ui-routes.md "Movement editor" → Layout 5 and "Conflicts"):
//   - the first change creates the draft (POST with the type and the document); later changes replace the
//     whole draft (PUT with the last ETag); `onCreated` gets the new id so the route can be replaced.
//   - debounce 700 ms, maximum wait 1.5 s under continuous changes; never two requests in flight: the next
//     request waits for the previous ETag, and the newest document is never dropped.
//   - status "saving" → "saved"; a network error → "error" and `retry()` sends the newest document again.
// 412, 404 and `notDraft` belong to US3 and are not covered here.

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d1";
const VENDOR = "00000000-0000-0000-0000-0000000000a1";
const SHELF = "00000000-0000-0000-0000-0000000000e1";
const ARTICLE = "0195f6a0-0000-7000-8000-0000000000a1";
const LINE = "0195f6a0-0000-7000-8000-0000000000f1";

const FIRST = { vendorId: VENDOR, locationIds: [SHELF], lines: [] };
const SECOND = {
  vendorId: VENDOR,
  locationIds: [SHELF],
  lines: [{ id: LINE, articleId: ARTICLE, counts: [{ locationId: SHELF, quantity: 2 }] }],
};

type Send = Mock<(...args: unknown[]) => Promise<unknown>>;

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function setup(overrides: Partial<AutosaveOptions> = {}) {
  const send = vi.fn() as Send;
  const client = { send, getJson: vi.fn() } as unknown as ApiClient;
  const onCreated = vi.fn();
  const options: AutosaveOptions = {
    type: "delivery",
    client,
    draftId: null,
    etag: null,
    onCreated,
    ...overrides,
  };
  const hook = renderHook(() => useAutosave(options));
  return { ...hook, send, onCreated };
}

/** Lets the debounce and any queued request run. */
async function advance(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

describe("useAutosave", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it("the first change creates the draft, later changes replace it with the last ETag", async () => {
    const { result, send, onCreated } = setup();
    send.mockResolvedValueOnce({ data: { id: MOVEMENT }, etag: '"1"' });

    act(() => result.current.change(FIRST));
    await advance(700);

    expect(send).toHaveBeenCalledTimes(1);
    expect(send).toHaveBeenLastCalledWith("POST", "/api/stock-movements", {
      body: { type: "delivery", ...FIRST },
    });
    expect(onCreated).toHaveBeenCalledWith(MOVEMENT);

    send.mockResolvedValueOnce({ data: { id: MOVEMENT }, etag: '"2"' });
    act(() => result.current.change(SECOND));
    await advance(700);

    expect(send).toHaveBeenCalledTimes(2);
    expect(send).toHaveBeenLastCalledWith("PUT", `/api/stock-movements/${MOVEMENT}`, {
      body: SECOND,
      etag: '"1"',
    });
  });

  it("an existing draft is replaced with its own ETag from the first change on", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    send.mockResolvedValueOnce({ data: { id: MOVEMENT }, etag: '"1"' });

    act(() => result.current.change(SECOND));
    await advance(700);

    expect(send).toHaveBeenCalledWith("PUT", `/api/stock-movements/${MOVEMENT}`, {
      body: SECOND,
      etag: '"0"',
    });
  });

  it("waits 700 ms after the last change (debounce)", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    send.mockResolvedValue({ data: {}, etag: '"1"' });

    act(() => result.current.change(FIRST));
    await advance(300);
    act(() => result.current.change(SECOND));
    await advance(600);
    expect(send).not.toHaveBeenCalled();

    await advance(100);
    expect(send).toHaveBeenCalledTimes(1);
    expect(send).toHaveBeenCalledWith(
      "PUT",
      expect.any(String),
      expect.objectContaining({ body: SECOND }),
    );
  });

  it("saves at the latest 1.5 s under continuous changes (maximum wait)", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    send.mockResolvedValue({ data: {}, etag: '"1"' });

    act(() => result.current.change(FIRST));
    await advance(400);
    act(() => result.current.change(SECOND));
    await advance(400);
    act(() => result.current.change(FIRST));
    await advance(400);
    act(() => result.current.change(SECOND));
    await advance(300);

    expect(send).toHaveBeenCalledTimes(1);
  });

  it("never has two requests in flight; the next one waits for the ETag and keeps the newest document", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    const first = deferred<{ data: unknown; etag: string }>();
    send.mockReturnValueOnce(first.promise);

    act(() => result.current.change(FIRST));
    await advance(700);
    act(() => result.current.change(SECOND));
    await advance(2000);

    expect(send).toHaveBeenCalledTimes(1);

    send.mockResolvedValueOnce({ data: {}, etag: '"2"' });
    await act(async () => {
      first.resolve({ data: {}, etag: '"1"' });
      await vi.advanceTimersByTimeAsync(0);
    });

    expect(send).toHaveBeenCalledTimes(2);
    expect(send).toHaveBeenLastCalledWith("PUT", `/api/stock-movements/${MOVEMENT}`, {
      body: SECOND,
      etag: '"1"',
    });
  });

  it("shows saving while a request is in flight and saved afterwards", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    const pending = deferred<{ data: unknown; etag: string }>();
    send.mockReturnValueOnce(pending.promise);

    expect(result.current.status).toBe("idle");
    act(() => result.current.change(SECOND));
    await advance(700);
    expect(result.current.status).toBe("saving");

    await act(async () => {
      pending.resolve({ data: {}, etag: '"1"' });
    });
    expect(result.current.status).toBe("saved");
  });

  it("a network error shows error, and retry sends the newest document again", async () => {
    const { result, send } = setup();
    send.mockRejectedValueOnce(new NetworkError());

    act(() => result.current.change(FIRST));
    await advance(700);
    expect(result.current.status).toBe("error");

    act(() => result.current.change(SECOND));
    send.mockResolvedValueOnce({ data: { id: MOVEMENT }, etag: '"1"' });
    act(() => result.current.retry());
    await advance(0);

    expect(result.current.status).toBe("saved");
    expect(send).toHaveBeenLastCalledWith("POST", "/api/stock-movements", {
      body: { type: "delivery", ...SECOND },
    });
  });
});
