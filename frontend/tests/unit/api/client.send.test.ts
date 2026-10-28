import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ApiError,
  NetworkError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
} from "../../../src/api/client";
import type { AuthClient } from "../../../src/auth/authClient";

// Assumed API (implemented by T017):
//   ApiClient.send<T>(method: "POST" | "PUT" | "DELETE", path: string,
//     options?: { body?: unknown; etag?: string }): Promise<{ data: T | undefined; etag: string | null }>
//   ValidationError extends ApiError, with `errors: Record<string, string[]>` (field -> codes), status 400 or 409
//   PreconditionFailedError extends ApiError (status 412)
//   NotFoundError extends ApiError (status 404)

const account = { homeAccountId: "h" } as AccountInfo;
const scopes = ["api://x/access_as_user"];

function setup() {
  const auth = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok-123" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient;
  const client = createApiClient({ auth, account, scopes, onSessionExpired: vi.fn() });
  return { client };
}

function problem(status: number, body: Record<string, unknown>): Response {
  return new Response(JSON.stringify({ status, traceId: "trace-1", ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });
}

describe("api client send()", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/admin/lieferanten");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("sends a JSON body with Content-Type and returns the parsed response and its ETag", async () => {
    fetchMock.mockResolvedValue(
      new Response(JSON.stringify({ id: "v1", name: "Dekowelt GmbH" }), {
        status: 201,
        headers: { "Content-Type": "application/json", ETag: '"00000000000007D1"' },
      }),
    );
    const { client } = setup();

    const result = await client.send<{ id: string; name: string }>("POST", "/api/vendors", {
      body: { name: "Dekowelt GmbH", calculationFactor: 2.5 },
    });

    expect(result).toEqual({
      data: { id: "v1", name: "Dekowelt GmbH" },
      etag: '"00000000000007D1"',
    });
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("/api/vendors");
    expect(init.method).toBe("POST");
    expect(JSON.parse(init.body as string)).toEqual({
      name: "Dekowelt GmbH",
      calculationFactor: 2.5,
    });
    const headers = init.headers as Record<string, string>;
    expect(headers["Content-Type"]).toBe("application/json");
    expect(headers.Authorization).toBe("Bearer tok-123");
    expect(headers["If-Match"]).toBeUndefined();
  });

  it("sends If-Match exactly as given when an etag is passed", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    const { client } = setup();

    await client.send("DELETE", "/api/vendors/v1", { etag: '"00000000000007D1"' });

    const [, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(init.method).toBe("DELETE");
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"00000000000007D1"');
  });

  it("sends neither a body nor Content-Type when there is no body", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    const { client } = setup();

    const result = await client.send("DELETE", "/api/vendors/v1", { etag: '"00000000000007D1"' });

    expect(result).toEqual({ data: undefined, etag: null });
    const [, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(init.body).toBeUndefined();
    expect((init.headers as Record<string, string>)["Content-Type"]).toBeUndefined();
  });

  it("throws ValidationError with the field to codes map on 400", async () => {
    fetchMock.mockResolvedValue(
      problem(400, {
        title: "One or more validation errors occurred.",
        errors: { name: ["required"], calculationFactor: ["outOfRange", "tooManyDecimals"] },
      }),
    );
    const { client } = setup();

    const error = await client.send("POST", "/api/vendors", { body: {} }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ValidationError);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ValidationError).status).toBe(400);
    expect((error as ValidationError).errors).toEqual({
      name: ["required"],
      calculationFactor: ["outOfRange", "tooManyDecimals"],
    });
  });

  it("throws ValidationError with name duplicate on 409", async () => {
    fetchMock.mockResolvedValue(
      problem(409, {
        title: "Duplicate name.",
        errors: { name: ["duplicate"] },
      }),
    );
    const { client } = setup();

    const error = await client
      .send("PUT", "/api/vendors/v1", {
        body: { name: "DEKOWELT GmbH" },
        etag: '"00000000000007D1"',
      })
      .catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ValidationError);
    expect((error as ValidationError).status).toBe(409);
    expect((error as ValidationError).errors).toEqual({ name: ["duplicate"] });
  });

  it("throws PreconditionFailedError on 412", async () => {
    fetchMock.mockResolvedValue(problem(412, { title: "The vendor was changed in the meantime." }));
    const { client } = setup();

    const error = await client
      .send("PUT", "/api/vendors/v1", { body: { name: "x" }, etag: '"00000000000007D1"' })
      .catch((e: unknown) => e);

    expect(error).toBeInstanceOf(PreconditionFailedError);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as PreconditionFailedError).status).toBe(412);
  });

  it("throws NotFoundError on 404", async () => {
    fetchMock.mockResolvedValue(problem(404, { title: "Not found." }));
    const { client } = setup();

    const error = await client
      .send("DELETE", "/api/vendors/v1", { etag: '"00000000000007D1"' })
      .catch((e: unknown) => e);

    expect(error).toBeInstanceOf(NotFoundError);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as NotFoundError).status).toBe(404);
  });

  it("keeps throwing a plain ApiError for other failures, with the traceId", async () => {
    fetchMock.mockResolvedValue(problem(500, { title: "Boom" }));
    const { client } = setup();

    const error = await client.send("POST", "/api/vendors", { body: {} }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).not.toBeInstanceOf(ValidationError);
    expect(error).not.toBeInstanceOf(PreconditionFailedError);
    expect(error).not.toBeInstanceOf(NotFoundError);
    expect((error as ApiError).status).toBe(500);
    expect((error as ApiError).traceId).toBe("trace-1");
  });

  it("keeps mapping a rejected fetch to NetworkError", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    const { client } = setup();

    await expect(
      client.send("PUT", "/api/vendors/v1", { body: {}, etag: '"00000000000007D1"' }),
    ).rejects.toBeInstanceOf(NetworkError);
  });
});
