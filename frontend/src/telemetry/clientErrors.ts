// Frontend error reporting to POST /api/client-errors (ClientErrorReport, data-model.md).
// Reporting never throws and never blocks the UI. Nothing is sent without an access token, so
// reports start only once the user is signed in.

/** Request body of `POST /api/client-errors`. The server adds the user from the session. */
export interface ClientErrorReport {
  message: string;
  stack?: string;
  route: string;
  releaseVersion: string;
  traceId: string;
  occurredAt: string;
}

export interface ClientErrorReporterOptions {
  releaseVersion: string;
  /** Returns a bearer token for the API, or `undefined` when no user is signed in. */
  getAccessToken: () => Promise<string | undefined>;
  /** Defaults to the global `fetch`; injected by tests. */
  fetchImpl?: typeof fetch;
}

export interface ReportDetails {
  /** Reuse the Fehler-ID that the UI shows; a new one is generated when omitted. */
  traceId?: string;
}

export interface ClientErrorReporter {
  /** Sends one report. The returned promise always resolves. */
  report(error: unknown, details?: ReportDetails): Promise<void>;
}

const MAX_MESSAGE_LENGTH = 1000;
const MAX_STACK_LENGTH = 8000;
const MAX_ROUTE_LENGTH = 300;
const ENDPOINT = "/api/client-errors";

function randomHex(bytes: number): string {
  const data = crypto.getRandomValues(new Uint8Array(bytes));
  if (data.every((b) => b === 0)) {
    data[bytes - 1] = 1;
  }
  return Array.from(data, (b) => b.toString(16).padStart(2, "0")).join("");
}

/** A new 32-character lowercase hex trace id (W3C trace-id format). */
export function createTraceId(): string {
  return randomHex(16);
}

function truncate(value: string, max: number): string {
  return value.length > max ? value.slice(0, max) : value;
}

function describeError(error: unknown): { message: string; stack?: string } {
  if (error instanceof Error) {
    return { message: error.message || error.name, stack: error.stack };
  }
  if (typeof error === "string") {
    return { message: error };
  }
  try {
    return { message: String(error) };
  } catch {
    return { message: "" };
  }
}

export function createClientErrorReporter(
  options: ClientErrorReporterOptions,
): ClientErrorReporter {
  const send: typeof fetch = options.fetchImpl ?? ((input, init) => fetch(input, init));

  return {
    async report(error, details = {}) {
      try {
        const token = await options.getAccessToken();
        if (!token) {
          return;
        }

        const traceId = details.traceId ?? createTraceId();
        const described = describeError(error);
        const report: ClientErrorReport = {
          message: truncate(described.message || "Unknown error", MAX_MESSAGE_LENGTH),
          route: truncate(window.location.pathname, MAX_ROUTE_LENGTH),
          releaseVersion: options.releaseVersion,
          traceId,
          occurredAt: new Date().toISOString(),
        };
        if (described.stack) {
          report.stack = truncate(described.stack, MAX_STACK_LENGTH);
        }

        await send(ENDPOINT, {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            Accept: "application/json",
            Authorization: `Bearer ${token}`,
            traceparent: `00-${traceId}-${randomHex(8)}-01`,
          },
          body: JSON.stringify(report),
        });
      } catch {
        // Telemetry must never break the app, so every failure is dropped silently.
      }
    },
  };
}

let activeReporter: ClientErrorReporter | undefined;

/**
 * Reports through the reporter installed by `installClientErrorTelemetry`. Does nothing when no
 * telemetry is installed (for example before sign-in).
 */
export function reportClientError(error: unknown, details?: ReportDetails): Promise<void> {
  return activeReporter?.report(error, details) ?? Promise.resolve();
}

/**
 * Installs `window.onerror` and `unhandledrejection` handlers that report through a new reporter.
 * Returns a function that restores the previous `window.onerror` and stops reporting.
 */
export function installClientErrorTelemetry(options: ClientErrorReporterOptions): () => void {
  const reporter = createClientErrorReporter(options);
  const previousOnError = window.onerror;
  const previousReporter = activeReporter;

  const onError: OnErrorEventHandler = (message, _source, _lineno, _colno, error) => {
    void reporter.report(error ?? (typeof message === "string" ? message : "Unknown error"));
    return undefined;
  };
  const onRejection = (event: Event) => {
    void reporter.report((event as Event & { reason?: unknown }).reason);
  };

  window.onerror = onError;
  window.addEventListener("unhandledrejection", onRejection);
  activeReporter = reporter;

  return () => {
    if (window.onerror === onError) {
      window.onerror = previousOnError;
    }
    window.removeEventListener("unhandledrejection", onRejection);
    if (activeReporter === reporter) {
      activeReporter = previousReporter;
    }
  };
}
