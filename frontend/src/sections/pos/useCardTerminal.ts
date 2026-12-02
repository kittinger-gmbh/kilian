import { useEffect, useState } from "react";
import type { CardTerminalSummary } from "./types";
import { usePosApi } from "./usePosApi";

/** FR-011 / SC-006: the terminal status is at most 30 s old; the sales page asks every 10 s (research R8). */
const POLL_MS = 10_000;

const isVisible = () => document.visibilityState !== "hidden";

export interface CardTerminalState {
  /** The register's terminal: the last answer, else the one the page already has. */
  terminal: CardTerminalSummary | null;
  /** False until the first request after the hook became active has ended; `terminal` may be old until then. */
  checked: boolean;
}

/**
 * The register's card terminal: the one the page already has, then the answer of `GET …/card-terminal`. While `active` the hook
 * asks at once, then every 10 s while the tab is visible, and at once when it becomes visible again. The sales page is active
 * from the first article in the basket, so the status is fresh when the payment step opens. A failed request keeps the last
 * known terminal.
 */
export function useCardTerminal(
  registerId: string,
  initial: CardTerminalSummary | null | undefined,
  active: boolean,
): CardTerminalState {
  const api = usePosApi();
  // `undefined`: no answer yet, the initial terminal stands. `null` is an answer: the register has no terminal.
  const [fetched, setFetched] = useState<CardTerminalSummary | null | undefined>(undefined);
  const [checked, setChecked] = useState(false);

  useEffect(() => {
    if (!active) return;
    let alive = true;
    let inFlight = false;
    const refresh = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const next = await api.getCardTerminal(registerId);
        if (alive) setFetched(next);
      } catch {
        // The last known terminal stays.
      } finally {
        inFlight = false;
        if (alive) setChecked(true);
      }
    };
    void refresh();
    const timer = window.setInterval(() => {
      if (isVisible()) void refresh();
    }, POLL_MS);
    const onVisibility = () => {
      if (isVisible()) void refresh();
    };
    document.addEventListener("visibilitychange", onVisibility);
    return () => {
      alive = false;
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", onVisibility);
    };
  }, [api, registerId, active]);

  return { terminal: fetched !== undefined ? fetched : (initial ?? null), checked };
}
