import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import type { ApiClient } from "../../../src/api/client";
import {
  ConflictError,
  NetworkError,
  NotFoundError,
  PreconditionFailedError,
} from "../../../src/api/client";
import { useAutosave, type AutosaveOptions } from "../../../src/sections/stock/useAutosave";

// Contract (research R4, ui-routes.md "Movement editor" → Layout 5 and "Conflicts"):
//   - the first change creates the draft (POST with the type and the document); later changes replace the
//     whole draft (PUT with the last ETag); `onCreated` gets the new id so the route can be replaced.
//   - debounce 700 ms, maximum wait 1.5 s under continuous changes; never two requests in flight: the next
//     request waits for the previous ETag, and the newest document is never dropped.
//   - status "saving" → "saved"; a network error → "error" and `retry()` sends the newest document again.
//   - 412, 404 and `notDraft` (US3) go to `onError`; the page turns them into messages and navigation (tested in the
//     "refusals of the draft lifecycle" block below). Unsaved changes mark the page dirty (beforeunload).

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

  it("flush sends the waiting document at once and reports the stored document to onSaved", async () => {
    const onSaved = vi.fn();
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"', onSaved });
    send.mockResolvedValue({ data: {}, etag: '"1"' });

    act(() => result.current.change(FIRST));
    act(() => result.current.flush());
    await advance(0);

    expect(send).toHaveBeenCalledTimes(1);
    expect(onSaved).toHaveBeenCalledWith(expect.objectContaining({ document: FIRST }));
    await advance(2000);
    expect(send).toHaveBeenCalledTimes(1);
  });

  it("flush with a request in flight sends the newest document right after it, never two at once", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    const first = deferred<unknown>();
    send.mockReturnValueOnce(first.promise);
    send.mockResolvedValue({ data: {}, etag: '"2"' });

    act(() => result.current.change(SECOND));
    await advance(700);
    act(() => result.current.change(FIRST));
    act(() => result.current.flush());
    await advance(0);
    expect(send).toHaveBeenCalledTimes(1);

    first.resolve({ data: {}, etag: '"1"' });
    await advance(0);
    expect(send).toHaveBeenCalledTimes(2);
    expect(send).toHaveBeenLastCalledWith("PUT", expect.any(String), {
      body: FIRST,
      etag: '"1"',
    });
  });

  it("flush without a waiting document does nothing", async () => {
    const { result, send } = setup({ draftId: MOVEMENT, etag: '"0"' });
    act(() => result.current.flush());
    await advance(0);
    expect(send).not.toHaveBeenCalled();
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

describe("useAutosave: refusals of the draft lifecycle (US3)", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  function setupWith(initial: Partial<AutosaveOptions> = {}) {
    const send = vi.fn() as Send;
    const client = { send, getJson: vi.fn() } as unknown as ApiClient;
    const onError = vi.fn<(error: unknown) => boolean>(() => true);
    const hook = renderHook((props: AutosaveOptions) => useAutosave(props), {
      initialProps: {
        type: "delivery",
        client,
        draftId: MOVEMENT,
        etag: '"0"',
        onCreated: vi.fn(),
        onError,
        ...initial,
      } as AutosaveOptions,
    });
    return { ...hook, send, onError };
  }

  it("412 hands the error with the current movement to onError, drops unsent changes and sends nothing more", async () => {
    const { result, send, onError } = setupWith();
    const current = { id: MOVEMENT, etag: '"9"', lines: [] };
    send.mockRejectedValueOnce(new PreconditionFailedError(undefined, current));

    act(() => result.current.change(SECOND));
    await advance(700);

    expect(onError).toHaveBeenCalledTimes(1);
    const error = onError.mock.calls[0]?.[0];
    expect(error).toBeInstanceOf(PreconditionFailedError);
    expect((error as PreconditionFailedError).current).toEqual(current);
    expect(result.current.status).toBe("idle");
    expect(result.current.dirty).toBe(false);

    await advance(5000);
    expect(send).toHaveBeenCalledTimes(1);
  });

  it("after a handled 412 the next change is saved with the ETag the caller hands over", async () => {
    const { result, send, rerender } = setupWith();
    send.mockRejectedValueOnce(
      new PreconditionFailedError(undefined, { id: MOVEMENT, etag: '"9"' }),
    );
    act(() => result.current.change(FIRST));
    await advance(700);

    rerender({
      type: "delivery",
      client: { send, getJson: vi.fn() } as unknown as ApiClient,
      draftId: MOVEMENT,
      etag: '"9"',
      onCreated: vi.fn(),
      onError: vi.fn(() => true),
    });
    send.mockResolvedValueOnce({ data: {}, etag: '"10"' });
    act(() => result.current.change(SECOND));
    await advance(700);

    expect(send).toHaveBeenLastCalledWith("PUT", `/api/stock-movements/${MOVEMENT}`, {
      body: SECOND,
      etag: '"9"',
    });
  });

  it("404 goes to onError and nothing is retried", async () => {
    const { result, send, onError } = setupWith();
    send.mockRejectedValueOnce(new NotFoundError());

    act(() => result.current.change(SECOND));
    await advance(700);
    await advance(5000);

    expect(onError.mock.calls[0]?.[0]).toBeInstanceOf(NotFoundError);
    expect(result.current.status).toBe("idle");
    expect(send).toHaveBeenCalledTimes(1);
  });

  it("409 notDraft goes to onError with its code and nothing is retried", async () => {
    const { result, send, onError } = setupWith();
    send.mockRejectedValueOnce(new ConflictError({ code: "notDraft" }));

    act(() => result.current.change(SECOND));
    await advance(700);
    await advance(5000);

    const error = onError.mock.calls[0]?.[0];
    expect(error).toBeInstanceOf(ConflictError);
    expect((error as ConflictError).code).toBe("notDraft");
    expect(result.current.status).toBe("idle");
    expect(send).toHaveBeenCalledTimes(1);
  });

  it("an error that onError does not handle keeps the document for retry and reads as dirty", async () => {
    const { result, send } = setupWith({ onError: () => false });
    send.mockRejectedValueOnce(new NetworkError());

    act(() => result.current.change(SECOND));
    await advance(700);

    expect(result.current.status).toBe("error");
    expect(result.current.dirty).toBe(true);
  });

  it("dirty is true while waiting, saving and after a failure; false once saved", async () => {
    const { result, send } = setupWith();
    const pending = deferred<{ data: unknown; etag: string }>();
    send.mockReturnValueOnce(pending.promise);

    expect(result.current.dirty).toBe(false);
    act(() => result.current.change(SECOND));
    expect(result.current.dirty).toBe(true);
    await advance(700);
    expect(result.current.dirty).toBe(true);

    await act(async () => {
      pending.resolve({ data: {}, etag: '"1"' });
    });
    expect(result.current.dirty).toBe(false);
  });

  it("asks the browser before the page is left while changes are unsaved", async () => {
    const { result, send } = setupWith({ onError: () => false });
    send.mockRejectedValueOnce(new NetworkError());
    act(() => result.current.change(SECOND));
    await advance(700);

    const unsaved = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(unsaved);
    expect(unsaved.defaultPrevented).toBe(true);
  });

  it("does not ask the browser once everything is saved", async () => {
    const { result, send } = setupWith();
    send.mockResolvedValueOnce({ data: {}, etag: '"1"' });
    act(() => result.current.change(SECOND));
    await advance(700);
    expect(result.current.status).toBe("saved");

    const saved = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(saved);
    expect(saved.defaultPrevented).toBe(false);
  });
});
