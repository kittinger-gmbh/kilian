import { InteractionRequiredAuthError } from "@azure/msal-browser";
import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ApiError,
  NetworkError,
  SessionExpiredError,
  createApiClient,
  createTraceparent,
} from "../../src/api/client";
import type { AuthClient } from "../../src/auth/authClient";

const account = { homeAccountId: "h" } as AccountInfo;
const scopes = ["api://x/access_as_user"];

function setup(acquire = vi.fn().mockResolvedValue({ accessToken: "tok-123" })) {
  const auth = {
    acquireTokenSilent: acquire,
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient;
  const onSessionExpired = vi.fn();
  const client = createApiClient({ auth, account, scopes, onSessionExpired });
  return { auth, onSessionExpired, client };
}

describe("api client", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState(null, "", "/admin");
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("sends the bearer token and a valid traceparent", async () => {
    fetchMock.mockResolvedValue(new Response(JSON.stringify({ ok: 1 }), { status: 200 }));
    const { auth, client } = setup();

    await expect(client.getJson("/api/me")).resolves.toEqual({ ok: 1 });

    expect(auth.acquireTokenSilent).toHaveBeenCalledWith({ account, scopes });
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("/api/me");
    const headers = init.headers as Record<string, string>;
    expect(headers.Authorization).toBe("Bearer tok-123");
    expect(headers.traceparent).toMatch(/^00-(?!0{32})[0-9a-f]{32}-(?!0{16})[0-9a-f]{16}-01$/);
  });

  it("creates a new traceparent per call", () => {
    expect(createTraceparent()).not.toBe(createTraceparent());
  });

  it("on 401 announces the expired session and calls loginRedirect", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 401 }));
    const { auth, onSessionExpired, client } = setup();

    await expect(client.getJson("/api/me")).rejects.toBeInstanceOf(SessionExpiredError);

    expect(onSessionExpired).toHaveBeenCalledOnce();
    expect(auth.loginRedirect).toHaveBeenCalledWith({ scopes, state: "/admin" });
  });

  it("on InteractionRequiredAuthError does the same without calling the API", async () => {
    const { auth, onSessionExpired, client } = setup(
      vi.fn().mockRejectedValue(new InteractionRequiredAuthError("login_required", "")),
    );

    await expect(client.getJson("/api/me")).rejects.toBeInstanceOf(SessionExpiredError);

    expect(fetchMock).not.toHaveBeenCalled();
    expect(onSessionExpired).toHaveBeenCalledOnce();
    expect(auth.loginRedirect).toHaveBeenCalledOnce();
  });

  it("maps a rejected fetch to NetworkError", async () => {
    fetchMock.mockRejectedValue(new TypeError("Failed to fetch"));
    const { client } = setup();
    await expect(client.getJson("/api/me")).rejects.toBeInstanceOf(NetworkError);
  });

  it("exposes the ProblemDetails traceId", async () => {
    fetchMock.mockResolvedValue(
      new Response(JSON.stringify({ title: "x", traceId: "abc123" }), { status: 500 }),
    );
    const { client } = setup();

    const error = await client.getJson("/api/me").catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(500);
    expect((error as ApiError).traceId).toBe("abc123");
  });
});
