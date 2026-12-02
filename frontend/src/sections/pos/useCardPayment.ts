import { markCardPaymentFollowed } from "./cardMessages";
import { useCallback, useEffect, useRef, useState } from "react";
import type { CardPayment, CardPaymentAnswer, CardPaymentStart } from "./types";
import { usePosApi } from "./usePosApi";

/** Research R4: the payment screen asks for the payment every second while it is active. */
const POLL_MS = 1_000;

export interface CardPaymentController {
  /** The payment this screen follows; null before a start and after `clear`. */
  payment: CardPayment | null;
  /** The `ETag` of the last answer, for abort and resolve (US2). */
  etag: string | null;
  /** The start request is out and not answered yet. */
  starting: boolean;
  /** Starts a payment; resolves when the server has taken it, rejects with the client's errors (a refusal is a `ConflictError`). */
  start(body: CardPaymentStart): Promise<void>;
  /** Reads the register's current payment and follows it when there is one; true when there was one. */
  refresh(): Promise<boolean>;
  /** Forgets the payment (after its outcome was handled). */
  clear(): void;
  /** Asks the terminal to abort the payment with the ETag of the last answer; the answer replaces the followed payment. Rejects with the client's errors (409, 412). */
  abort(etag: string): Promise<void>;
  /** Resolves the unclear payment as failed (Admin); the answer replaces the followed payment. Rejects with the client's errors (409, 412). */
  resolve(etag: string): Promise<void>;
}

/**
 * One card payment of a register: start, follow it every second while it is active, stop on a final status. `initial` is a
 * payment read when the page opened (resume). The caller reacts to the final status; this hook only reports it.
 */
export function useCardPayment(
  registerId: string,
  initial?: CardPaymentAnswer | null,
): CardPaymentController {
  const api = usePosApi();
  const [held, setHeld] = useState<CardPaymentAnswer | null>(initial ?? null);
  const [starting, setStarting] = useState(false);
  const alive = useRef(true);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const paymentId = held?.payment.id ?? null;
  const active = held?.payment.active ?? false;

  useEffect(() => {
    if (paymentId !== null && active) markCardPaymentFollowed(paymentId);
  }, [paymentId, active]);

  useEffect(() => {
    if (paymentId === null || !active) return;
    let cancelled = false;
    let timer: number | undefined;
    const tick = async () => {
      let ended = false;
      try {
        const answer = await api.getCurrentCardPayment(registerId);
        if (cancelled) return;
        if (answer && answer.payment.id === paymentId) {
          setHeld(answer);
          ended = !answer.payment.active;
        }
      } catch {
        // A failed request is tried again on the next tick; the server settles the payment meanwhile (R4).
      }
      if (!cancelled && !ended) timer = window.setTimeout(() => void tick(), POLL_MS);
    };
    timer = window.setTimeout(() => void tick(), POLL_MS);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [api, registerId, paymentId, active]);

  const start = useCallback(
    async (body: CardPaymentStart) => {
      setStarting(true);
      try {
        const answer = await api.startCardPayment(registerId, body);
        if (alive.current) setHeld(answer);
      } finally {
        if (alive.current) setStarting(false);
      }
    },
    [api, registerId],
  );

  const refresh = useCallback(async () => {
    try {
      const answer = await api.getCurrentCardPayment(registerId);
      if (answer && answer.payment.active && alive.current) {
        setHeld(answer);
        return true;
      }
    } catch {
      // Not known: the caller shows its own failure.
    }
    return false;
  }, [api, registerId]);

  const clear = useCallback(() => setHeld(null), []);

  // The answer of abort and resolve replaces the followed payment; its ETag is kept when the answer carries none.
  const abort = useCallback(
    async (etag: string) => {
      const answer = await api.abortCardPayment(registerId, etag);
      if (alive.current) {
        setHeld((previous) => ({
          payment: answer.payment,
          etag: answer.etag ?? previous?.etag ?? null,
        }));
      }
    },
    [api, registerId],
  );

  const resolve = useCallback(
    async (etag: string) => {
      if (paymentId === null) return;
      const answer = await api.resolveCardPayment(registerId, paymentId, etag);
      if (alive.current) setHeld(answer);
    },
    [api, registerId, paymentId],
  );

  return {
    payment: held?.payment ?? null,
    etag: held?.etag ?? null,
    starting,
    start,
    refresh,
    clear,
    abort,
    resolve,
  };
}
