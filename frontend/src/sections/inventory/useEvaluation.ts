import { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import {
  changeCriteria,
  parseEvaluationCriteria,
  resetFilters,
  toApiParams,
  toSearchParams,
  type EvaluationCriteria,
} from "./evaluationQuery";
import type { InventoryEvaluation } from "./types";

export interface EvaluationError {
  network: boolean;
  traceId?: string;
}

/** The latest answer (or failure) of the request identified by `key`. */
interface Answer {
  key: string;
  data: InventoryEvaluation | null;
  error: EvaluationError | null;
}

function describe(error: unknown): EvaluationError {
  return {
    network: error instanceof NetworkError,
    traceId: error instanceof ApiError ? error.traceId : undefined,
  };
}

/**
 * The evaluation of one run: the criteria and the page live in the address (`replace`, so typing does not
 * flood the history); a request that is replaced is aborted. While the next answer is on its way, `data`
 * still holds the previous one and `loading` is true.
 */
export function useEvaluation(runId: string) {
  const { api } = useResourceApi("/api/inventory-runs");
  const [searchParams, setSearchParams] = useSearchParams();
  const criteria = useMemo(() => parseEvaluationCriteria(searchParams), [searchParams]);

  const navigateTo = useCallback(
    (next: EvaluationCriteria) => {
      setSearchParams(toSearchParams(next), { replace: true });
    },
    [setSearchParams],
  );

  /** Changes one or more criteria; the page starts again on page 1. */
  const update = useCallback(
    (change: Partial<Omit<EvaluationCriteria, "page">>) => {
      navigateTo(changeCriteria(criteria, change));
    },
    [criteria, navigateTo],
  );

  const setPage = useCallback(
    (page: number) => {
      navigateTo({ ...criteria, page });
    },
    [criteria, navigateTo],
  );

  const resetAllFilters = useCallback(() => {
    navigateTo(resetFilters(criteria));
  }, [criteria, navigateTo]);

  const [attempt, setAttempt] = useState(0);
  const query = toApiParams(criteria).toString();
  const key = `${attempt}:${runId}:${query}`;
  const [answer, setAnswer] = useState<Answer | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    const path = `/api/inventory-runs/${encodeURIComponent(runId)}/evaluation?${query}`;
    api.getJson<InventoryEvaluation>(path, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) {
          setAnswer({ key, data, error: null });
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted && !(error instanceof SessionExpiredError)) {
          setAnswer((current) => ({
            key,
            data: current?.data ?? null,
            error: describe(error),
          }));
        }
      },
    );
    return () => controller.abort();
  }, [api, key, runId, query]);

  const loading = answer?.key !== key;

  /** Asks the server again after a failure. */
  const reload = useCallback(() => setAttempt((current) => current + 1), []);

  return {
    criteria,
    update,
    setPage,
    resetFilters: resetAllFilters,
    data: answer?.data ?? null,
    error: answer?.error ?? null,
    loading,
    reload,
  };
}
