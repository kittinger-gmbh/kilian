import { useCallback, useEffect, useState } from "react";
import { ApiError, NetworkError, SessionExpiredError } from "../../../api/client";
import { useCustomerApi } from "../../customers/useCustomers";
import type { RetentionDueItem } from "../../customers/types";

export type RetentionState =
  | { status: "loading" }
  | { status: "ready"; items: RetentionDueItem[] }
  | { status: "error"; network: boolean; traceId?: string };

/** The customers due for anonymisation or deletion within 30 days, by due date (`customers.manage`). */
export function useRetentionDue() {
  const { dueForRetention } = useCustomerApi();
  const [state, setState] = useState<RetentionState>({ status: "loading" });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let cancelled = false;
    dueForRetention().then(
      (items) => {
        if (!cancelled) setState({ status: "ready", items });
      },
      (error: unknown) => {
        if (cancelled || error instanceof SessionExpiredError) return;
        setState({
          status: "error",
          network: error instanceof NetworkError,
          traceId: error instanceof ApiError ? error.traceId : undefined,
        });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [dueForRetention, attempt]);

  const retry = useCallback(() => {
    setState({ status: "loading" });
    setAttempt((n) => n + 1);
  }, []);

  return { state, retry };
}
