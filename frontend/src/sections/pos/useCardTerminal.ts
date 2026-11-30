import { useEffect, useState } from "react";
import type { CardTerminalSummary } from "./types";
import { usePosApi } from "./usePosApi";

/** FR-011 / SC-006: the terminal status is at most 30 s old; the payment step asks every 10 s (research R8). */
const POLL_MS = 10_000;

const isVisible = () => document.visibilityState !== "hidden";

/**
 * The register's card terminal: the one the page already has, then the answer of `GET …/card-terminal` every 10 s while the
 * tab is visible, and at once when it becomes visible again. A failed request keeps the last known terminal.
 */
export function useCardTerminal(
  registerId: string,
  initial: CardTerminalSummary | null | undefined,
): CardTerminalSummary | null {
  const api = usePosApi();
  const [terminal, setTerminal] = useState<CardTerminalSummary | null>(initial ?? null);

  useEffect(() => {
    let alive = true;
    let inFlight = false;
    const refresh = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const next = await api.getCardTerminal(registerId);
        if (alive) setTerminal(next);
      } catch {
        // The last known terminal stays.
      } finally {
        inFlight = false;
      }
    };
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
  }, [api, registerId]);

  return terminal;
}
