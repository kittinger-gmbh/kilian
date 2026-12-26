import { InteractionRequiredAuthError } from "@azure/msal-browser";
import type { AccountInfo, AuthClient } from "../auth/authClient";
import { currentPath } from "../auth/authClient";
import { formatPercentage } from "../sections/admin/taxRates/formatPercentage";
import type { BookingPreview, InventoryRunRef } from "../sections/inventory/types";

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

/** The article that already carries an EAN or a manufacturer number (409 `eanAssigned`, `manufacturerNumberAssigned`). */
export interface ArticleRef {
  id: string;
  name: string;
}

function toArticleRef(value: unknown): ArticleRef | undefined {
  if (typeof value !== "object" || value === null) {
    return undefined;
  }
  const article = value as Partial<Record<keyof ArticleRef, unknown>>;
  if (typeof article.id !== "string" || typeof article.name !== "string") {
    return undefined;
  }
  return { id: article.id, name: article.name };
}

/** A movement named by a refusal (409 `alreadyReverted`). */
export interface MovementRef {
  id: string;
  type: "delivery" | "transfer" | "correction";
  status: string;
  createdAt: string;
}

/**
 * A line named by a stock refusal: `stockChanged` gives the stored and the current base stock, `insufficientStock`
 * the article, location and available stock.
 */
export interface StockConflictLine {
  lineId: string;
  articleId?: string;
  locationId?: string;
  baseStock?: number;
  currentStock?: number;
  available?: number;
}

function toStringArray(value: unknown): string[] | undefined {
  return Array.isArray(value) && value.every((item) => typeof item === "string")
    ? [...value]
    : undefined;
}

/** A transaction named by a refusal (409 `alreadyCancelled`): the cancellation's id and number. */
/** The `detail.code` of a refusal (contract `PosRefusal`, e.g. `cardRefundFailed`: `refundNotAllowed`). */
function refusalDetailCode(detail: unknown): string | undefined {
  if (typeof detail !== "object" || detail === null) {
    return undefined;
  }
  const code = (detail as { code?: unknown }).code;
  return typeof code === "string" ? code : undefined;
}

/** The register named by a fiscal refusal: `details.register` of the `Refusal` schema, or a top-level `register`. */
function refusalRegister(problem: { details?: unknown; register?: unknown }): string | undefined {
  if (typeof problem.register === "string") {
    return problem.register;
  }
  const details = problem.details;
  if (typeof details === "object" && details !== null) {
    const name = (details as { register?: unknown }).register;
    return typeof name === "string" ? name : undefined;
  }
  return undefined;
}

function toTransactionRef(value: unknown): { id: string; number: number } | undefined {
  if (typeof value !== "object" || value === null) {
    return undefined;
  }
  const ref = value as { id?: unknown; number?: unknown };
  return typeof ref.id === "string" && typeof ref.number === "number"
    ? { id: ref.id, number: ref.number }
    : undefined;
}

function toMovementRef(value: unknown): MovementRef | undefined {
  if (typeof value !== "object" || value === null) {
    return undefined;
  }
  const movement = value as Partial<Record<keyof MovementRef, unknown>>;
  if (
    typeof movement.id !== "string" ||
    (movement.type !== "delivery" &&
      movement.type !== "transfer" &&
      movement.type !== "correction") ||
    typeof movement.status !== "string" ||
    typeof movement.createdAt !== "string"
  ) {
    return undefined;
  }
  return {
    id: movement.id,
    type: movement.type,
    status: movement.status,
    createdAt: movement.createdAt,
  };
}

/** The run of a `runExists` refusal; `undefined` unless it has the run's id, location and Stichtag. */
function toInventoryRunRef(value: unknown): InventoryRunRef | undefined {
  if (typeof value !== "object" || value === null) {
    return undefined;
  }
  const run = value as Partial<Record<keyof InventoryRunRef, unknown>>;
  const location = run.location as Partial<Record<"id" | "name", unknown>> | null | undefined;
  if (
    typeof run.id !== "string" ||
    typeof run.inventoryDate !== "string" ||
    typeof location !== "object" ||
    location === null ||
    typeof location.id !== "string" ||
    typeof location.name !== "string"
  ) {
    return undefined;
  }
  return run as InventoryRunRef;
}

function toStockConflictLines(value: unknown): StockConflictLine[] | undefined {
  if (!Array.isArray(value)) {
    return undefined;
  }
  const lines: StockConflictLine[] = [];
  for (const item of value as Partial<Record<keyof StockConflictLine, unknown>>[]) {
    if (typeof item !== "object" || item === null || typeof item.lineId !== "string") {
      return undefined;
    }
    const line: StockConflictLine = { lineId: item.lineId };
    if (typeof item.articleId === "string") line.articleId = item.articleId;
    if (typeof item.locationId === "string") line.locationId = item.locationId;
    if (typeof item.baseStock === "number") line.baseStock = item.baseStock;
    if (typeof item.currentStock === "number") line.currentStock = item.currentStock;
    if (typeof item.available === "number") line.available = item.available;
    lines.push(line);
  }
  return lines;
}

/** The inventory refusal codes (`InventoryRefusal` in the contract). */
const INVENTORY_LOOKUP_CODES = ["noArticle", "invalidEan"];

/**
 * 409 without `errors`: a business conflict identified by `code` (`inUse`, `reactivationBlocked`,
 * `hasArticles`, `eanAssigned`, `manufacturerNumberAssigned`, `customRangeExhausted`, and the stockkeeping refusals `hasStock`, `fixedReason`,
 * `hasStockMovements`, `hasInventoryEntries`, `hasInventoryRuns`, `notDraft`, `notFinalized`, `alreadyReverted`, `noLines`, `incomplete`, `zeroQuantity`,
 * `articleDeleted`, `locationInactive`, `stockChanged`, `insufficientStock`, `directionNotAllowed`, `vendorMismatch`, `headerLocked`, `articleInactive`,
 * and the inventory refusals `runExists`, `dateNotAfterBooked`, `locked`, `booked`, `hasEntries`, `notOpen`, `notClosed`, `tooEarly`, `bookingChanged`).
 * The lookup refusals `noArticle` and `invalidEan` come with 422 instead of 409; they are also a `ConflictError`, with `status` 422.
 */
export class ConflictError extends ApiError {
  readonly code?: string;
  /** For `runExists`: the run that exists for the location and date. */
  readonly run?: InventoryRunRef;
  /** For `dateNotAfterBooked`: the Stichtag of the last booked run of the location. */
  readonly lastBookedDate?: string;
  /** For `tooEarly`: the first day the run can be closed. */
  readonly closableFrom?: string;
  /** For `bookingChanged`: the preview as it is now; the booking has not been written. */
  readonly preview?: BookingPreview;
  /** For `invalidEan`: the input as sent. */
  readonly input?: string;
  /** For `inUse`: how many items use the resource. For `hasArticles`: how many articles. */
  readonly count?: number;
  /** For `reactivationBlocked`: the deactivated item that blocks it. */
  readonly blockedBy?: BlockedBy;
  /** For `eanAssigned`: the normalised EAN that is already taken. */
  readonly ean?: string;
  /** For `eanAssigned` and `manufacturerNumberAssigned`: the article that carries the EAN or the number. */
  readonly article?: ArticleRef;
  /** For `hasStock` of an article: the total stock that keeps it from being deactivated. */
  readonly stockTotal?: number;
  /** For `incomplete`: the missing header fields; for `headerLocked`: the locked fields that changed (`sourceLocationId`, `reasonId`, …). */
  readonly fields?: string[];
  /** For `zeroQuantity`, `articleDeleted` and `vendorMismatch`: the lines concerned. */
  readonly lineIds?: string[];
  /** For `locationInactive`: the inactive locations. */
  readonly locationIds?: string[];
  /** For `directionNotAllowed`: the direction the reason allows (`increase` or `decrease`); `lineIds` are the lines against it. */
  readonly direction?: string;
  /** For `alreadyReverted`: the movement that already reverts the one refused. */
  readonly movement?: MovementRef;
  /** For the label print refusal `noEan`: the article without a main EAN. */
  readonly articleId?: string;
  /** For `commissionArticle` (Inventur): the name of the commission article that was refused. */
  readonly articleName?: string;
  /** For `stockChanged` and `insufficientStock`: the lines with their stock figures. */
  readonly lines?: StockConflictLine[];
  /** For the register refusals `dayClosed` and `dayNotClosed`: the business day (yyyy-MM-dd). */
  readonly date?: string;
  /** For `insufficientCash`: the cash in the register (euros). */
  readonly available?: number;
  /** For `locationInactive` (cancellation): the name of the deactivated stock location. */
  readonly location?: string;
  /** For `alreadyCancelled`: the cancellation that exists (its id and number). */
  readonly cancellation?: { id: string; number: number };
  /** For `usedByRegisters` (stock location deactivation): the names of the active registers on the location. */
  readonly names?: string[];
  /** For the label print refusal `printerUnavailable`: the printer's status (`switchedOff`, `paused`, …). */
  readonly printerStatus?: string;
  /** For `cardRefundFailed`: `detail.code` (`refundNotAllowed`, `notRefundable`, `serviceUnavailable`). */
  readonly detailCode?: string;
  /** For `customerInactive` from the card lookup: the name of the deactivated customer (shown by the till). */
  readonly displayName?: string;
  /** For the fiscal refusal `queueInUse`: the name of the register that holds the queue (`details.register` or `register`). */
  readonly register?: string;

  constructor(
    detail: {
      /** 409, or 422 for the lookup refusals `noArticle` and `invalidEan`. */
      status?: 409 | 422;
      code?: string;
      count?: number;
      stockTotal?: number;
      blockedBy?: BlockedBy;
      ean?: string;
      article?: ArticleRef;
      fields?: string[];
      lineIds?: string[];
      locationIds?: string[];
      direction?: string;
      movement?: MovementRef;
      lines?: StockConflictLine[];
      articleId?: string;
      articleName?: string;
      run?: InventoryRunRef;
      lastBookedDate?: string;
      closableFrom?: string;
      preview?: BookingPreview;
      input?: string;
      date?: string;
      available?: number;
      location?: string;
      cancellation?: { id: string; number: number };
      names?: string[];
      printerStatus?: string;
      detailCode?: string;
      displayName?: string;
      register?: string;
    },
    traceId?: string,
  ) {
    super(detail.status ?? 409, traceId);
    this.name = "ConflictError";
    this.code = detail.code;
    this.count = detail.count;
    this.stockTotal = detail.stockTotal;
    this.blockedBy = detail.blockedBy;
    this.ean = detail.ean;
    this.article = detail.article;
    this.fields = detail.fields;
    this.lineIds = detail.lineIds;
    this.locationIds = detail.locationIds;
    this.direction = detail.direction;
    this.movement = detail.movement;
    this.lines = detail.lines;
    this.articleId = detail.articleId;
    this.articleName = detail.articleName;
    this.run = detail.run;
    this.lastBookedDate = detail.lastBookedDate;
    this.closableFrom = detail.closableFrom;
    this.preview = detail.preview;
    this.input = detail.input;
    this.date = detail.date;
    this.available = detail.available;
    this.location = detail.location;
    this.cancellation = detail.cancellation;
    this.names = detail.names;
    this.printerStatus = detail.printerStatus;
    this.detailCode = detail.detailCode;
    this.displayName = detail.displayName;
    this.register = detail.register;
  }
}

/**
 * 412: the resource changed since the ETag was read. Movement endpoints answer with the current movement (`current`), so the
 * editor can show it without another request; other resources send no body and `current` stays `undefined`.
 * `refusal` is the `X-Kilian-Refusal` header: `articleChanged` when an inventory entry's `articleEtag` is stale, and `current`
 * is then the current article.
 */
export class PreconditionFailedError extends ApiError {
  readonly current?: unknown;
  readonly refusal?: string;

  constructor(traceId?: string, current?: unknown, refusal?: string) {
    super(412, traceId);
    this.name = "PreconditionFailedError";
    this.current = current;
    this.refusal = refusal;
  }
}

/** 404: the resource does not exist (any more). */
export class NotFoundError extends ApiError {
  /** The refusal `code` of the problem body, where the endpoint names one (`printerNotFound`, `articleNotFound`). */
  readonly code?: string;

  constructor(traceId?: string, code?: string) {
    super(404, traceId);
    this.name = "NotFoundError";
    this.code = code;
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
  /** Sent unchanged as `If-None-Match` (the first save of a company profile sends `*`). */
  ifNoneMatch?: string;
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
  /** For binary answers (the receipt preview PNG). */
  sendForBlob(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    options?: SendOptions,
  ): Promise<Blob>;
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
    if (options.ifNoneMatch !== undefined) {
      headers["If-None-Match"] = options.ifNoneMatch;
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
        customerCount?: unknown;
        stockTotal?: unknown;
        blockedBy?: unknown;
        ean?: unknown;
        article?: unknown;
        fields?: unknown;
        lineIds?: unknown;
        locationIds?: unknown;
        direction?: unknown;
        movement?: unknown;
        lines?: unknown;
        articleId?: unknown;
        name?: unknown;
        etag?: unknown;
        run?: unknown;
        lastBookedDate?: unknown;
        closableFrom?: unknown;
        preview?: unknown;
        input?: unknown;
        date?: unknown;
        available?: unknown;
        location?: unknown;
        cancellation?: unknown;
        names?: unknown;
        printerStatus?: unknown;
        detail?: unknown;
        displayName?: unknown;
        details?: unknown;
        register?: unknown;
      } = {};
      try {
        problem = (await response.json()) as typeof problem;
      } catch {
        // No ProblemDetails body.
      }
      const traceId = typeof problem.traceId === "string" ? problem.traceId : undefined;
      const lookupRefusal =
        response.status === 422 &&
        typeof problem.code === "string" &&
        INVENTORY_LOOKUP_CODES.includes(problem.code);
      if ((response.status === 409 && problem.errors === undefined) || lookupRefusal) {
        const blocked = problem.blockedBy as BlockedByWire | null | undefined;
        throw new ConflictError(
          {
            status: response.status as 409 | 422,
            code: typeof problem.code === "string" ? problem.code : undefined,
            run: toInventoryRunRef(problem.run),
            lastBookedDate:
              typeof problem.lastBookedDate === "string" ? problem.lastBookedDate : undefined,
            closableFrom:
              typeof problem.closableFrom === "string" ? problem.closableFrom : undefined,
            preview:
              typeof problem.preview === "object" && problem.preview !== null
                ? (problem.preview as BookingPreview)
                : undefined,
            input: typeof problem.input === "string" ? problem.input : undefined,
            // `customerCount` is the discount level refusal (discountLevelInUse); it is read as the count.
            count:
              typeof problem.count === "number"
                ? problem.count
                : typeof problem.customerCount === "number"
                  ? problem.customerCount
                  : undefined,
            stockTotal: typeof problem.stockTotal === "number" ? problem.stockTotal : undefined,
            blockedBy: toBlockedBy(blocked),
            ean: typeof problem.ean === "string" ? problem.ean : undefined,
            article: toArticleRef(problem.article),
            fields: toStringArray(problem.fields),
            lineIds: toStringArray(problem.lineIds),
            locationIds: toStringArray(problem.locationIds),
            direction: typeof problem.direction === "string" ? problem.direction : undefined,
            movement: toMovementRef(problem.movement),
            lines: toStockConflictLines(problem.lines),
            articleId: typeof problem.articleId === "string" ? problem.articleId : undefined,
            // `name` is the article of a `commissionArticle` refusal (Inventur); no other refusal sends it.
            articleName: typeof problem.name === "string" ? problem.name : undefined,
            date: typeof problem.date === "string" ? problem.date : undefined,
            available: typeof problem.available === "number" ? problem.available : undefined,
            location: typeof problem.location === "string" ? problem.location : undefined,
            cancellation: toTransactionRef(problem.cancellation),
            detailCode: refusalDetailCode(problem.detail),
            register: refusalRegister(problem),
            names: toStringArray(problem.names),
            printerStatus:
              typeof problem.printerStatus === "string" ? problem.printerStatus : undefined,
            displayName: typeof problem.displayName === "string" ? problem.displayName : undefined,
          },
          traceId,
        );
      }
      if (response.status === 400 || response.status === 409) {
        throw new ValidationError(response.status, toFieldErrors(problem.errors), traceId);
      }
      if (response.status === 412) {
        const refusal = response.headers.get("X-Kilian-Refusal") ?? undefined;
        throw new PreconditionFailedError(
          traceId,
          refusal !== undefined || typeof problem.etag === "string" ? problem : undefined,
          refusal,
        );
      }
      if (response.status === 404) {
        throw new NotFoundError(
          traceId,
          typeof problem.code === "string" ? problem.code : undefined,
        );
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

  async function sendForBlob(
    method: "GET" | "POST" | "PUT" | "DELETE",
    path: string,
    options?: SendOptions,
  ): Promise<Blob> {
    const response = await request(method, path, options);
    return response.blob();
  }

  return { getJson, send, sendForBlob };
}
