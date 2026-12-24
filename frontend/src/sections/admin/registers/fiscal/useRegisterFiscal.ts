import { useCallback, useMemo } from "react";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  SessionExpiredError,
  ValidationError,
  createApiClient,
} from "../../../../api/client";
import { useAuth } from "../../../../auth/authContext";
import type { components } from "../../../../api/schema";

/** Everything the tab shows (schema `RegisterFiscal`). */
export type RegisterFiscal = components["schemas"]["RegisterFiscal"];
/** The shared SCU step, the certificate serial and the fiskaltrust settings (schema `FiscalSettings`). */
export type FiscalSettings = components["schemas"]["FiscalSettings"];
export type SpecialReceiptResult = components["schemas"]["SpecialReceiptResult"];
export type ReceiptPrintResult = components["schemas"]["ReceiptPrintResult"];
/** One page of the table "Sonderbelege" (schema `SpecialReceiptPage`). */
export type SpecialReceiptPage = components["schemas"]["SpecialReceiptPage"];
export type SpecialReceiptRow = components["schemas"]["SpecialReceiptRow"];
/** One outage of the register (schema `FiscalOutage`). */
export type FiscalOutage = components["schemas"]["FiscalOutage"];
/** One DEP export of the register (schema `FiscalExport`). */
export type FiscalExport = components["schemas"]["FiscalExport"];

/** The steps `PUT /api/registers/{id}/fiscal/steps/{step}` accepts. */
export type FiscalStep = "fonRegistered" | "startReceiptChecked" | "fonDeregistered";

/**
 * Outcome of a write. `refused` is a 409 with its refusal `code` (`register` names the other register of
 * `queueInUse`); `conflict` is 412 (the register changed), `gone` 404, `invalid` a 400 with field errors.
 */
export type FiscalWriteResult<T> =
  | { kind: "saved"; data: T }
  | { kind: "refused"; code: string; register?: string }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "failed" };

/** The register's name and ETag (`If-Match` of the queue connection) with its fiscal overview and the shared settings. */
export interface FiscalTabData {
  name: string;
  etag: string;
  fiscal: RegisterFiscal;
  /** `null` when the shared settings could not be read; the tab then shows the SCU step as not done. */
  settings: FiscalSettings | null;
}

/**
 * Reads and writes the fiscal setup of one register (`fiscal.manage`): the overview, the queue connection, the step
 * stamps, the shared SCU step, the start receipt and the state of its print.
 */
export function useRegisterFiscal() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );

  /** The register (name, ETag), `GET /api/registers/{id}/fiscal` and `GET /api/fiscal/settings`, together. */
  const load = useCallback(
    async (registerId: string): Promise<FiscalTabData> => {
      const path = `/api/registers/${encodeURIComponent(registerId)}`;
      const [register, fiscal, settings] = await Promise.all([
        api.send<{ name: string; etag?: string }>("GET", path),
        api.getJson<RegisterFiscal>(`${path}/fiscal`),
        api.getJson<FiscalSettings>("/api/fiscal/settings").catch(() => null),
      ]);
      return {
        name: register.data?.name ?? "",
        etag: register.etag ?? register.data?.etag ?? "",
        fiscal,
        settings,
      };
    },
    [api],
  );

  const write = useCallback(
    async <T>(
      method: "POST" | "PUT",
      path: string,
      options?: { body?: unknown; etag?: string },
    ): Promise<FiscalWriteResult<T>> => {
      try {
        const { data } = await api.send<T>(method, path, options);
        if (data === undefined) {
          return { kind: "failed" };
        }
        return { kind: "saved", data };
      } catch (error) {
        if (error instanceof ConflictError && error.code !== undefined) {
          return { kind: "refused", code: error.code, register: error.register };
        }
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        if (error instanceof PreconditionFailedError) {
          return { kind: "conflict" };
        }
        if (error instanceof NotFoundError) {
          return { kind: "gone" };
        }
        if (error instanceof SessionExpiredError) {
          throw error;
        }
        return { kind: "failed" };
      }
    },
    [api],
  );

  /** `PUT /api/registers/{id}/fiscal/queue`: checks the queue with the fiskaltrust cloud cashbox (up to 10 s) and stores it. */
  const connectQueue = useCallback(
    (registerId: string, queueId: string, etag: string) =>
      write<RegisterFiscal>(
        "PUT",
        `/api/registers/${encodeURIComponent(registerId)}/fiscal/queue`,
        {
          body: { queueId },
          etag,
        },
      ),
    [write],
  );

  /** `PUT /api/registers/{id}/fiscal/steps/{step}`: an idempotent stamp. */
  const markStep = useCallback(
    (registerId: string, step: FiscalStep) =>
      write<RegisterFiscal>(
        "PUT",
        `/api/registers/${encodeURIComponent(registerId)}/fiscal/steps/${step}`,
      ),
    [write],
  );

  /** `PUT /api/fiscal/settings/scu-registered`: the signature device step, once for all registers. */
  const markScuRegistered = useCallback(
    () => write<FiscalSettings>("PUT", "/api/fiscal/settings/scu-registered"),
    [write],
  );

  /** `POST /api/registers/{id}/special-receipts` with `kind: "start"`; `id` makes a repeat idempotent. */
  const createStartReceipt = useCallback(
    (registerId: string, id: string) =>
      write<SpecialReceiptResult>(
        "POST",
        `/api/registers/${encodeURIComponent(registerId)}/special-receipts`,
        { body: { id, kind: "start" } },
      ),
    [write],
  );

  /** `PUT /api/registers/{id}/fiscal/outages/{outageId}/reported`: stamps an outage as reported to FinanzOnline. */
  const markOutageReported = useCallback(
    (registerId: string, outageId: string) =>
      write<RegisterFiscal>(
        "PUT",
        `/api/registers/${encodeURIComponent(registerId)}/fiscal/outages/${encodeURIComponent(outageId)}/reported`,
      ),
    [write],
  );

  /** `PUT /api/registers/{id}/fiscal/yearly-receipts/{transactionId}/checked`: stamps a yearly receipt as checked (idempotent). */
  const markYearlyReceiptChecked = useCallback(
    (registerId: string, transactionId: string) =>
      write<RegisterFiscal>(
        "PUT",
        `/api/registers/${encodeURIComponent(registerId)}/fiscal/yearly-receipts/${encodeURIComponent(transactionId)}/checked`,
      ),
    [write],
  );

  /** `POST /api/registers/{id}/fiscal/exports/done`: records a DEP-7 export made in the fiskaltrust portal (`from`, `to` as calendar dates). */
  const markExportDone = useCallback(
    (registerId: string, period: { from: string; to: string }) =>
      write<FiscalExport>(
        "POST",
        `/api/registers/${encodeURIComponent(registerId)}/fiscal/exports/done`,
        { body: period },
      ),
    [write],
  );

  /** `POST /api/registers/{id}/special-receipts` with `kind: "stop"`; `confirmation` is the typed name of the Kassa. */
  const recordStopReceipt = useCallback(
    (registerId: string, id: string, confirmation: string) =>
      write<SpecialReceiptResult>(
        "POST",
        `/api/registers/${encodeURIComponent(registerId)}/special-receipts`,
        { body: { id, kind: "stop", confirmation } },
      ),
    [write],
  );

  /** `GET /api/pos/registers/{id}/receipt-prints/{printId}`: the state of one print. */
  const getPrint = useCallback(
    (registerId: string, printId: string) =>
      api.getJson<ReceiptPrintResult>(
        `/api/pos/registers/${encodeURIComponent(registerId)}/receipt-prints/${encodeURIComponent(printId)}`,
      ),
    [api],
  );

  /** `GET /api/registers/{id}/fiscal/special-receipts`: the special receipts of a period (`from`, `to` as `yyyy-MM-dd`), 50 per page. */
  const listSpecialReceipts = useCallback(
    (registerId: string, query: { from: string; to: string; page: number }, signal?: AbortSignal) =>
      api.getJson<SpecialReceiptPage>(
        `/api/registers/${encodeURIComponent(registerId)}/fiscal/special-receipts?from=${encodeURIComponent(query.from)}&to=${encodeURIComponent(query.to)}&page=${query.page}`,
        { signal },
      ),
    [api],
  );

  return {
    load,
    listSpecialReceipts,
    connectQueue,
    markStep,
    markScuRegistered,
    createStartReceipt,
    markOutageReported,
    markYearlyReceiptChecked,
    markExportDone,
    recordStopReceipt,
    getPrint,
  };
}
