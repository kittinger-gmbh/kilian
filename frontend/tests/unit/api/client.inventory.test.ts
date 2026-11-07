import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ApiError,
  ConflictError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
} from "../../../src/api/client";
import type { AuthClient } from "../../../src/auth/authClient";

const account = { homeAccountId: "h" } as AccountInfo;
const scopes = ["api://x/access_as_user"];
const RUN_ID = "0195f6a0-0000-7000-8000-000000000010";
const ARTICLE_ID = "0195f6a0-0000-7000-8000-000000000002";

const runRef = {
  id: RUN_ID,
  location: { id: "s1", name: "Laden", isActive: true },
  inventoryDate: "2026-12-31",
};

function setup() {
  const auth = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok-123" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient;
  return createApiClient({ auth, account, scopes, onSessionExpired: vi.fn() });
}

function problem(
  status: number,
  body: Record<string, unknown>,
  headers: Record<string, string> = {},
): Response {
  return new Response(JSON.stringify({ status, traceId: "trace-1", ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json", ...headers },
  });
}

describe("api client: inventory 409 refusals", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/inventur");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  async function refusal(body: Record<string, unknown>): Promise<ConflictError> {
    fetchMock.mockResolvedValue(problem(409, body));
    return (await setup()
      .send("POST", "/api/inventory-runs", { body: {} })
      .catch((e: unknown) => e)) as ConflictError;
  }

  it("exposes the existing run for runExists", async () => {
    const error = await refusal({ code: "runExists", run: runRef });
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.code).toBe("runExists");
    expect(error.run).toEqual(runRef);
  });

  it("exposes the last booked date for dateNotAfterBooked", async () => {
    const error = await refusal({ code: "dateNotAfterBooked", lastBookedDate: "2026-06-30" });
    expect(error.code).toBe("dateNotAfterBooked");
    expect(error.lastBookedDate).toBe("2026-06-30");
  });

  it("exposes the locked fields for locked", async () => {
    const error = await refusal({ code: "locked", fields: ["locationId", "inventoryDate"] });
    expect(error.code).toBe("locked");
    expect(error.fields).toEqual(["locationId", "inventoryDate"]);
  });

  it.each([["booked"], ["notOpen"], ["notClosed"]])("exposes the code %s", async (code) => {
    const error = await refusal({ code });
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.code).toBe(code);
  });

  it("exposes the count of entries for hasEntries", async () => {
    const error = await refusal({ code: "hasEntries", count: 7 });
    expect(error.code).toBe("hasEntries");
    expect(error.count).toBe(7);
  });

  it("exposes the closable date for tooEarly", async () => {
    const error = await refusal({ code: "tooEarly", closableFrom: "2027-01-01" });
    expect(error.code).toBe("tooEarly");
    expect(error.closableFrom).toBe("2027-01-01");
  });

  it("exposes the booking preview for bookingChanged", async () => {
    const preview = {
      articleCount: 2,
      valueChange: -12.5,
      negativeStock: [{ article: { id: ARTICLE_ID, name: "Kerze" }, lowestStock: -1 }],
    };
    const error = await refusal({ code: "bookingChanged", preview });
    expect(error.code).toBe("bookingChanged");
    expect(error.preview).toEqual(preview);
  });

  it("leaves the inventory details undefined for other conflicts", async () => {
    const error = await refusal({ code: "inUse", count: 1 });
    expect(error.run).toBeUndefined();
    expect(error.lastBookedDate).toBeUndefined();
    expect(error.closableFrom).toBeUndefined();
    expect(error.preview).toBeUndefined();
    expect(error.input).toBeUndefined();
  });
});

describe("api client: inventory lookup refusals (422)", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/inventur/x");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("throws a ConflictError with the normalised EAN for noArticle", async () => {
    fetchMock.mockResolvedValue(problem(422, { code: "noArticle", ean: "4006381333931" }));
    const error = (await setup()
      .send("POST", `/api/inventory-runs/${RUN_ID}/scans`, { body: {} })
      .catch((e: unknown) => e)) as ConflictError;
    expect(error).toBeInstanceOf(ConflictError);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).not.toBeInstanceOf(ValidationError);
    expect(error.status).toBe(422);
    expect(error.code).toBe("noArticle");
    expect(error.ean).toBe("4006381333931");
  });

  it("throws a ConflictError with the input as sent for invalidEan", async () => {
    fetchMock.mockResolvedValue(problem(422, { code: "invalidEan", input: "12345" }));
    const error = (await setup()
      .send("GET", `/api/inventory-runs/${RUN_ID}/lookup?q=12345`)
      .catch((e: unknown) => e)) as ConflictError;
    expect(error).toBeInstanceOf(ConflictError);
    expect(error.status).toBe(422);
    expect(error.code).toBe("invalidEan");
    expect(error.input).toBe("12345");
  });

  it("keeps other 422 answers as a plain ApiError", async () => {
    fetchMock.mockResolvedValue(problem(422, {}));
    const error = await setup()
      .send("GET", `/api/inventory-runs/${RUN_ID}/lookup?q=x`)
      .catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).not.toBeInstanceOf(ConflictError);
    expect((error as ApiError).status).toBe(422);
  });
});

describe("api client: articleChanged precondition", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/inventur/x");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("exposes the refusal header and the current article for a stale articleEtag", async () => {
    const article = {
      id: ARTICLE_ID,
      name: "Kerze",
      valuation: 3.5,
      etag: '"7"',
    };
    fetchMock.mockResolvedValue(problem(412, article, { "X-Kilian-Refusal": "articleChanged" }));
    const error = (await setup()
      .send("POST", `/api/inventory-runs/${RUN_ID}/entries`, { body: {} })
      .catch((e: unknown) => e)) as PreconditionFailedError;
    expect(error).toBeInstanceOf(PreconditionFailedError);
    expect(error.status).toBe(412);
    expect(error.refusal).toBe("articleChanged");
    expect(error.current).toMatchObject(article);
  });

  it("sets no refusal for an ordinary 412", async () => {
    fetchMock.mockResolvedValue(problem(412, { etag: '"3"' }));
    const error = (await setup()
      .send("PUT", `/api/inventory-runs/${RUN_ID}/entries/e1`, { body: {}, etag: '"1"' })
      .catch((e: unknown) => e)) as PreconditionFailedError;
    expect(error).toBeInstanceOf(PreconditionFailedError);
    expect(error.refusal).toBeUndefined();
  });
});
