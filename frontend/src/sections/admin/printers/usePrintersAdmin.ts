import { useCallback, useMemo } from "react";
import type { HistoryEntry } from "../../../components/HistoryList";
import {
  ApiError,
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
} from "../../../api/client";
import { useAuth } from "../../../auth/authContext";
import type { PrinterDetails } from "../../printers/types";

/** Body of `POST /api/printers` and `PUT /api/printers/{id}` (schema `PrinterInput`). */
export interface PrinterInput {
  name: string;
  model: string;
}

/** A printer with the ETag of its read or write (sent back as If-Match). */
export interface PrinterWithEtag {
  details: PrinterDetails;
  etag: string;
}

/**
 * A failed write: `invalid` carries the field codes (`name`: `required`, `tooLong`, `duplicate`; `certificate`: the
 * refusal codes), `conflict` is 412 (changed since it was read), `gone` is 404, `failed` any other failure.
 */
type WriteFailure =
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "failed" };

export type PrinterWriteResult = ({ kind: "saved" } & PrinterWithEtag) | WriteFailure;

/**
 * Outcome of a certificate upload. `invalid` carries the codes under `certificate` (`certificateInvalid`,
 * `certificateExpired`, `certificateWrongPrinter`, `certificateTooLong`, `certificateInUse`); `unavailable` is 503
 * (Entra could not be updated, nothing changed).
 */
export type CertificateWriteResult =
  ({ kind: "saved" } & PrinterWithEtag) | WriteFailure | { kind: "unavailable" };

/** Reads, creates, renames and sets the certificate of printers (admin pages, `printers.manage`). */
export function usePrintersAdmin() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );

  /** One printer with its ETag. Rejects with `NotFoundError` when it does not exist. */
  const get = useCallback(
    async (id: string): Promise<PrinterWithEtag> => {
      const { data, etag } = await api.send<PrinterDetails>(
        "GET",
        `/api/printers/${encodeURIComponent(id)}`,
      );
      if (data === undefined) {
        throw new Error("empty printer response");
      }
      return { details: data, etag: etag ?? "" };
    },
    [api],
  );

  /** Creates a printer; the answer carries its ETag for the details page. */
  const create = useCallback(
    async (input: PrinterInput): Promise<PrinterWriteResult> => {
      try {
        const { data, etag } = await api.send<PrinterDetails>("POST", "/api/printers", {
          body: input,
        });
        if (data === undefined) {
          return { kind: "failed" };
        }
        return { kind: "saved", details: data, etag: etag ?? "" };
      } catch (error) {
        return mapWriteError(error);
      }
    },
    [api],
  );

  /** Renames a printer (the model cannot change); If-Match with the ETag that was read. */
  const rename = useCallback(
    async (id: string, input: PrinterInput, etag: string): Promise<PrinterWriteResult> => {
      try {
        const { data, etag: next } = await api.send<PrinterDetails>(
          "PUT",
          `/api/printers/${encodeURIComponent(id)}`,
          { body: input, etag },
        );
        if (data === undefined) {
          return { kind: "failed" };
        }
        return { kind: "saved", details: data, etag: next ?? "" };
      } catch (error) {
        return mapWriteError(error);
      }
    },
    [api],
  );

  /**
   * Stores a certificate (`certificate` is the base64 of the `.cer` file): `PUT /api/printers/{id}/certificate`
   * (`CertificateUpload`, generated).
   */
  const uploadCertificate = useCallback(
    async (id: string, certificate: string, etag: string): Promise<CertificateWriteResult> => {
      try {
        const { data, etag: next } = await api.send<PrinterDetails>(
          "PUT",
          `/api/printers/${encodeURIComponent(id)}/certificate`,
          { body: { certificate }, etag },
        );
        if (data === undefined) {
          return { kind: "failed" };
        }
        return { kind: "saved", details: data, etag: next ?? "" };
      } catch (error) {
        if (error instanceof ApiError && error.status === 503) {
          return { kind: "unavailable" };
        }
        return mapWriteError(error);
      }
    },
    [api],
  );

  /**
   * Makes a printer the default (If-Match with the ETag that was read). The endpoint is `PUT /api/printers/{id}/default`
   * (task T065); the generated types do not have it yet.
   */
  const setDefault = useCallback(
    async (id: string, etag: string): Promise<PrinterWriteResult> => {
      try {
        const { data, etag: next } = await api.send<PrinterDetails>(
          "PUT",
          `/api/printers/${encodeURIComponent(id)}/default`,
          { etag },
        );
        if (data === undefined) {
          return { kind: "failed" };
        }
        return { kind: "saved", details: data, etag: next ?? "" };
      } catch (error) {
        return mapWriteError(error);
      }
    },
    [api],
  );

  /**
   * Withdraws the access of a printer ("Zugang entziehen"): `DELETE /api/printers/{id}/certificate` with If-Match. Idempotent.
   */
  const removeCertificate = useCallback(
    async (id: string, etag: string): Promise<PrinterWriteResult> => {
      try {
        const { data, etag: next } = await api.send<PrinterDetails>(
          "DELETE",
          `/api/printers/${encodeURIComponent(id)}/certificate`,
          { etag },
        );
        if (data === undefined) {
          return { kind: "failed" };
        }
        return { kind: "saved", details: data, etag: next ?? "" };
      } catch (error) {
        return mapWriteError(error);
      }
    },
    [api],
  );

  /**
   * Deletes a printer (If-Match). `defaultRefused` is 409 `defaultPrinter` (another label printer exists), `usedByRegisters`
   * is 409 with the names of the registers that choose this receipt printer (feature 012), `unavailable` is 503 (the
   * identity provider could not be updated, nothing was deleted).
   */
  const remove = useCallback(
    async (id: string, etag: string): Promise<DeleteResult> => {
      try {
        await api.send("DELETE", `/api/printers/${encodeURIComponent(id)}`, { etag });
        return { kind: "deleted" };
      } catch (error) {
        if (error instanceof ConflictError && error.code === "defaultPrinter") {
          return { kind: "defaultRefused" };
        }
        if (error instanceof ConflictError && error.code === "usedByRegisters") {
          return { kind: "usedByRegisters", names: error.names ?? [] };
        }
        if (error instanceof ApiError && error.status === 503) {
          return { kind: "unavailable" };
        }
        return mapWriteError(error);
      }
    },
    [api],
  );

  /** The history of one printer, newest first (`HistoryList`). Entity type `printer`. */
  const history = useCallback(
    (id: string) => api.getJson<HistoryEntry[]>(`/api/printers/${encodeURIComponent(id)}/history`),
    [api],
  );

  return { get, create, rename, uploadCertificate, setDefault, removeCertificate, remove, history };
}

/** Outcome of `DELETE /api/printers/{id}`. */
export type DeleteResult =
  | { kind: "deleted" }
  | { kind: "defaultRefused" }
  | { kind: "usedByRegisters"; names: string[] }
  | { kind: "unavailable" }
  | WriteFailure;

function mapWriteError(error: unknown): WriteFailure {
  if (error instanceof ValidationError) {
    return { kind: "invalid", errors: error.errors };
  }
  if (error instanceof PreconditionFailedError) {
    return { kind: "conflict" };
  }
  if (error instanceof NotFoundError) {
    return { kind: "gone" };
  }
  return { kind: "failed" };
}
