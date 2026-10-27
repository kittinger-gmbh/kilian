import { InteractionRequiredAuthError } from "@azure/msal-browser";
import type { AccountInfo, AuthClient } from "../auth/authClient";
import { currentPath } from "../auth/authClient";

/** The server answered with a non-success status other than 401. */
export class ApiError extends Error {
  readonly status: number;
  /** From the ProblemDetails body; shown to the user as Fehler-ID (`error.unexpected.body`). */
  readonly traceId?: string;

  constructor(status: number, traceId?: string) {
    super(`API request failed with status ${status}`);
    this.name = "ApiError";
    this.status = status;
    this.traceId = traceId;
  }
}

/** The server could not be reached (`error.network`). */
export class NetworkError extends Error {
  constructor() {
    super("The server could not be reached");
    this.name = "NetworkError";
  }
}

/** The session ended; the user is being redirected to sign in again. */
export class SessionExpiredError extends Error {
  constructor() {
    super("The session expired");
    this.name = "SessionExpiredError";
  }
}

export interface ApiClientOptions {
  auth: AuthClient;
  account: AccountInfo;
  scopes: string[];
  /** Called before `loginRedirect` so the UI can show `session.expired`. */
  onSessionExpired?: () => void;
}

export interface ApiClient {
  getJson<T>(path: string): Promise<T>;
}

function randomHex(bytes: number): string {
  const data = crypto.getRandomValues(new Uint8Array(bytes));
  if (data.every((b) => b === 0)) {
    data[bytes - 1] = 1;
  }
  return Array.from(data, (b) => b.toString(16).padStart(2, "0")).join("");
}

/** W3C Trace Context header: version-traceId-parentId-flags. */
export function createTraceparent(): string {
  return `00-${randomHex(16)}-${randomHex(8)}-01`;
}

export function createApiClient(options: ApiClientOptions): ApiClient {
  const { auth, account, scopes, onSessionExpired } = options;

  async function expireSession(): Promise<never> {
    onSessionExpired?.();
    await auth.loginRedirect({ scopes, state: currentPath() });
    throw new SessionExpiredError();
  }

  async function getJson<T>(path: string): Promise<T> {
    let token: string;
    try {
      token = (await auth.acquireTokenSilent({ account, scopes })).accessToken;
    } catch (error) {
      if (error instanceof InteractionRequiredAuthError) {
        return expireSession();
      }
      throw error;
    }

    let response: Response;
    try {
      response = await fetch(path, {
        headers: {
          Accept: "application/json",
          Authorization: `Bearer ${token}`,
          traceparent: createTraceparent(),
        },
      });
    } catch {
      throw new NetworkError();
    }

    if (response.status === 401) {
      return expireSession();
    }
    if (!response.ok) {
      let traceId: string | undefined;
      try {
        const problem = (await response.json()) as { traceId?: unknown };
        traceId = typeof problem.traceId === "string" ? problem.traceId : undefined;
      } catch {
        // No ProblemDetails body.
      }
      throw new ApiError(response.status, traceId);
    }
    return (await response.json()) as T;
  }

  return { getJson };
}
