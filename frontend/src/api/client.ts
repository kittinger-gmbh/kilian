import { InteractionRequiredAuthError } from "@azure/msal-browser";
import type { AccountInfo, AuthClient } from "../auth/authClient";
import { currentPath } from "../auth/authClient";
import { formatPercentage } from "../sections/admin/taxRates/formatPercentage";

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

/** 400 or 409 with a `errors` map of field name to machine-readable codes. */
export class ValidationError extends ApiError {
  readonly errors: Record<string, string[]>;

  constructor(status: number, errors: Record<string, string[]>, traceId?: string) {
    super(status, traceId);
    this.name = "ValidationError";
    this.errors = errors;
  }
}

/** What blocks a reactivation (409 `reactivationBlocked`). */
export interface BlockedBy {
  type: string;
  id: string;
  label: string;
}

/** The blocker as the API sends it: a tax rate has a `percentage`, a proceeds account a number and name. */
interface BlockedByWire {
  type?: unknown;
  id?: unknown;
  label?: unknown;
  percentage?: unknown;
  accountNumber?: unknown;
  name?: unknown;
}

function toBlockedBy(blocked: BlockedByWire | null | undefined): BlockedBy | undefined {
  if (!blocked || typeof blocked.type !== "string" || typeof blocked.id !== "string") {
    return undefined;
  }
  let label: string | undefined;
  if (typeof blocked.label === "string") {
    label = blocked.label;
  } else if (typeof blocked.percentage === "number") {
    label = formatPercentage(blocked.percentage);
  } else if (typeof blocked.accountNumber === "number" && typeof blocked.name === "string") {
    label = `${blocked.accountNumber} – ${blocked.name}`;
  }
  return label === undefined ? undefined : { type: blocked.type, id: blocked.id, label };
}

/** The article that already carries an EAN (409 `eanAssigned`). */
export interface ArticleRef {
  id: string;
  articleNumber: number;
  name: string;
}

function toArticleRef(value: unknown): ArticleRef | undefined {
  if (typeof value !== "object" || value === null) {
    return undefined;
  }
  const article = value as Partial<Record<keyof ArticleRef, unknown>>;
  if (
    typeof article.id !== "string" ||
    typeof article.articleNumber !== "number" ||
    typeof article.name !== "string"
  ) {
    return undefined;
  }
  return { id: article.id, articleNumber: article.articleNumber, name: article.name };
}

/**
 * 409 without `errors`: a business conflict identified by `code` (`inUse`, `reactivationBlocked`,
 * `hasArticles`, `eanAssigned`, `customRangeExhausted`).
 */
export class ConflictError extends ApiError {
  readonly code?: string;
  /** For `inUse`: how many items use the resource. For `hasArticles`: how many articles. */
  readonly count?: number;
  /** For `reactivationBlocked`: the deactivated item that blocks it. */
  readonly blockedBy?: BlockedBy;
  /** For `eanAssigned`: the normalised EAN that is already taken. */
  readonly ean?: string;
  /** For `eanAssigned`: the article that carries the EAN. */
  readonly article?: ArticleRef;

  constructor(
    detail: {
      code?: string;
      count?: number;
      blockedBy?: BlockedBy;
      ean?: string;
      article?: ArticleRef;
    },
    traceId?: string,
  ) {
    super(409, traceId);
    this.name = "ConflictError";
    this.code = detail.code;
    this.count = detail.count;
    this.blockedBy = detail.blockedBy;
    this.ean = detail.ean;
    this.article = detail.article;
  }
}

/** 412: the resource changed since the ETag was read. */
export class PreconditionFailedError extends ApiError {
  constructor(traceId?: string) {
    super(412, traceId);
    this.name = "PreconditionFailedError";
  }
}

/** 404: the resource does not exist (any more). */
export class NotFoundError extends ApiError {
  constructor(traceId?: string) {
    super(404, traceId);
    this.name = "NotFoundError";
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

export interface SendOptions {
  body?: unknown;
  /** Sent unchanged as `If-Match`. */
  etag?: string;
  /** Aborts the request. */
  signal?: AbortSignal;
}

export interface SendResult<T> {
  data: T | undefined;
  etag: string | null;
}

export interface ApiClient {
  /** With `signal`, aborting rejects with the fetch's `AbortError` (not a `NetworkError`). */
  getJson<T>(path: string, options?: { signal?: AbortSignal }): Promise<T>;
  send<T = void>(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    options?: SendOptions,
  ): Promise<SendResult<T>>;
}

function toFieldErrors(value: unknown): Record<string, string[]> {
  const result: Record<string, string[]> = {};
  if (typeof value === "object" && value !== null) {
    for (const [field, codes] of Object.entries(value)) {
      if (Array.isArray(codes)) {
        result[field] = codes.filter((c): c is string => typeof c === "string");
      }
    }
  }
  return result;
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

  async function request(
    method: string,
    path: string,
    options: SendOptions = {},
  ): Promise<Response> {
    let token: string;
    try {
      token = (await auth.acquireTokenSilent({ account, scopes })).accessToken;
    } catch (error) {
      if (error instanceof InteractionRequiredAuthError) {
        return expireSession();
      }
      throw error;
    }

    const headers: Record<string, string> = {
      Accept: "application/json",
      Authorization: `Bearer ${token}`,
      traceparent: createTraceparent(),
    };
    const init: RequestInit = { headers };
    if (options.signal) {
      init.signal = options.signal;
    }
    if (method !== "GET") {
      init.method = method;
    }
    if (options.body !== undefined) {
      headers["Content-Type"] = "application/json";
      init.body = JSON.stringify(options.body);
    }
    if (options.etag !== undefined) {
      headers["If-Match"] = options.etag;
    }

    let response: Response;
    try {
      response = await fetch(path, init);
    } catch (error) {
      if (options.signal?.aborted) {
        throw error;
      }
      throw new NetworkError();
    }

    if (response.status === 401) {
      return expireSession();
    }
    if (!response.ok) {
      let problem: {
        traceId?: unknown;
        errors?: unknown;
        code?: unknown;
        count?: unknown;
        blockedBy?: unknown;
        ean?: unknown;
        article?: unknown;
      } = {};
      try {
        problem = (await response.json()) as typeof problem;
      } catch {
        // No ProblemDetails body.
      }
      const traceId = typeof problem.traceId === "string" ? problem.traceId : undefined;
      if (response.status === 409 && problem.errors === undefined) {
        const blocked = problem.blockedBy as BlockedByWire | null | undefined;
        throw new ConflictError(
          {
            code: typeof problem.code === "string" ? problem.code : undefined,
            count: typeof problem.count === "number" ? problem.count : undefined,
            blockedBy: toBlockedBy(blocked),
            ean: typeof problem.ean === "string" ? problem.ean : undefined,
            article: toArticleRef(problem.article),
          },
          traceId,
        );
      }
      if (response.status === 400 || response.status === 409) {
        throw new ValidationError(response.status, toFieldErrors(problem.errors), traceId);
      }
      if (response.status === 412) {
        throw new PreconditionFailedError(traceId);
      }
      if (response.status === 404) {
        throw new NotFoundError(traceId);
      }
      throw new ApiError(response.status, traceId);
    }
    return response;
  }

  async function getJson<T>(path: string, options?: { signal?: AbortSignal }): Promise<T> {
    const response = await request("GET", path, { signal: options?.signal });
    return (await response.json()) as T;
  }

  async function send<T = void>(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    options?: SendOptions,
  ): Promise<SendResult<T>> {
    const response = await request(method, path, options);
    const text = await response.text();
    return {
      data: text === "" ? undefined : (JSON.parse(text) as T),
      etag: response.headers.get("ETag"),
    };
  }

  return { getJson, send };
}
