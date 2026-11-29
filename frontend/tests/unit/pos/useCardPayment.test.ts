// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step", research R4 (1 s poll while active, stop on a
// final status) and R5 (the sale travels with the start). The hook keeps the ETag of the last answer for abort and resolve (US2).
import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ConflictError } from "../../../src/api/client";
import { useCardPayment } from "../../../src/sections/pos/useCardPayment";
import { AuthWrapper } from "../labels/labelTestUtils";
import { REGISTER_ID, json } from "./posTestUtils";
import {
  cardPayment,
  paymentPolls,
  serveCard,
  settle,
  storedSale,
  tick,
  type CardPaymentStart,
} from "./cardTestUtils";

const body: CardPaymentStart = { sale: storedSale(), cashPart: 0 };

describe("useCardPayment", () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it("starts a payment: posts the body, reports starting meanwhile, then holds the payment", async () => {
    let release: (response: Response) => void = () => {};
    const { server } = serveCard();
    server.startAnswer = () => new Promise<Response>((resolve) => (release = resolve));
    const { result } = renderHook(() => useCardPayment(REGISTER_ID), { wrapper: AuthWrapper });
    expect(result.current.payment).toBeNull();
    expect(result.current.starting).toBe(false);

    let started: Promise<void> = Promise.resolve();
    act(() => {
      started = result.current.start(body);
    });
    await settle();
    expect(result.current.starting).toBe(true);
    expect(server.starts).toEqual([body]);

    await act(async () => {
      release(json(201, cardPayment({ status: "starting", progress: null })));
      await started;
    });
    expect(result.current.starting).toBe(false);
    expect(result.current.payment?.status).toBe("starting");
  });

  it("polls every second while the payment is active and keeps the newest ETag", async () => {
    const { server, fetchMock } = serveCard();
    const { result } = renderHook(() => useCardPayment(REGISTER_ID), { wrapper: AuthWrapper });
    await act(async () => result.current.start(body));
    expect(paymentPolls(fetchMock)).toBe(0);

    server.current = cardPayment({ progress: "waitingForPin" });
    server.etag = '"p2"';
    await tick(1_000);
    expect(paymentPolls(fetchMock)).toBe(1);
    expect(result.current.payment?.progress).toBe("waitingForPin");
    expect(result.current.etag).toBe('"p2"');

    server.etag = '"p3"';
    await tick(1_000);
    expect(paymentPolls(fetchMock)).toBe(2);
    expect(result.current.etag).toBe('"p3"');
  });

  it("stops polling once the status is final", async () => {
    const { server, fetchMock } = serveCard();
    const { result } = renderHook(() => useCardPayment(REGISTER_ID), { wrapper: AuthWrapper });
    await act(async () => result.current.start(body));

    server.current = cardPayment({ status: "failed", active: false, failureCode: "declined" });
    await tick(1_000);
    expect(result.current.payment?.status).toBe("failed");
    expect(result.current.payment?.active).toBe(false);
    const polls = paymentPolls(fetchMock);
    await tick(10_000);
    expect(paymentPolls(fetchMock)).toBe(polls);
  });

  it("keeps polling after a failed request", async () => {
    const { server, fetchMock } = serveCard();
    const { result } = renderHook(() => useCardPayment(REGISTER_ID), { wrapper: AuthWrapper });
    await act(async () => result.current.start(body));
    const real = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementationOnce(() => Promise.reject(new TypeError("Failed to fetch")));
    await tick(1_000);
    expect(paymentPolls(fetchMock)).toBe(1);
    fetchMock.mockImplementation(real);
    server.current = cardPayment({ progress: "processing" });
    await tick(1_000);
    expect(result.current.payment?.progress).toBe("processing");
  });

  it("follows a payment it is given (resume) and polls it", async () => {
    const { server, fetchMock } = serveCard();
    server.current = cardPayment({ progress: "waitingForSignature" });
    const initial = { payment: cardPayment(), etag: '"p0"' };
    const { result } = renderHook(() => useCardPayment(REGISTER_ID, initial), {
      wrapper: AuthWrapper,
    });
    expect(result.current.payment?.progress).toBe("waitingForCard");
    expect(result.current.etag).toBe('"p0"');
    await tick(1_000);
    expect(paymentPolls(fetchMock)).toBe(1);
    expect(result.current.payment?.progress).toBe("waitingForSignature");
  });

  it("does not poll a payment that already ended", async () => {
    const { fetchMock } = serveCard();
    const initial = {
      payment: cardPayment({ status: "succeeded", active: false }),
      etag: '"p0"',
    };
    renderHook(() => useCardPayment(REGISTER_ID, initial), { wrapper: AuthWrapper });
    await tick(5_000);
    expect(paymentPolls(fetchMock)).toBe(0);
  });

  it("rejects a refused start and holds no payment", async () => {
    const { server } = serveCard();
    server.startAnswer = () => json(409, { code: "terminalBusy" });
    const { result } = renderHook(() => useCardPayment(REGISTER_ID), { wrapper: AuthWrapper });
    let error: unknown;
    await act(async () => {
      await result.current.start(body).catch((caught: unknown) => (error = caught));
    });
    expect(error).toBeInstanceOf(ConflictError);
    expect((error as ConflictError).code).toBe("terminalBusy");
    expect(result.current.payment).toBeNull();
    expect(result.current.starting).toBe(false);
  });

  it("clear forgets the payment and stops polling", async () => {
    const { fetchMock } = serveCard();
    const { result } = renderHook(() => useCardPayment(REGISTER_ID), { wrapper: AuthWrapper });
    await act(async () => result.current.start(body));
    act(() => result.current.clear());
    expect(result.current.payment).toBeNull();
    await tick(5_000);
    expect(paymentPolls(fetchMock)).toBe(0);
  });
});
