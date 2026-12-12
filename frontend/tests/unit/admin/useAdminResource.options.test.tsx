import type { AccountInfo } from "@azure/msal-browser";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { AuthClient } from "../../../src/auth/authClient";
import { AuthContext } from "../../../src/auth/authContext";
import {
  requireBlocker,
  useAdminResource,
  useAdminResourceApi,
  type AdminResourceConfig,
} from "../../../src/sections/admin/useAdminResource";

const authValue = {
  client: {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient,
  account: { homeAccountId: "h" } as AccountInfo,
  scopes: ["s"],
  onSessionExpired: vi.fn(),
};

function wrapper({ children }: { children: ReactNode }) {
  return <AuthContext.Provider value={authValue as never}>{children}</AuthContext.Provider>;
}

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
const problem = (status: number) =>
  new Response(JSON.stringify({ status }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

interface Thing {
  id: string;
  name: string;
  etag: string;
}
const base: AdminResourceConfig<Thing> = { base: "/api/things" };

describe("useAdminResource options", () => {
  const fetchMock = vi.fn();
  beforeEach(() => vi.stubGlobal("fetch", fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });
  const calls = () => fetchMock.mock.calls.map(([url, init]) => `${init?.method ?? "GET"} ${url}`);

  it("refreshes the list after a 412 on an edit only when the config asks for it", async () => {
    for (const [config, expected] of [
      [base, ["GET /api/things", "PUT /api/things/1"]],
      [
        { ...base, refreshOnUpdateConflict: true },
        ["GET /api/things", "PUT /api/things/1", "GET /api/things"],
      ],
    ] as const) {
      fetchMock.mockReset();
      fetchMock.mockResolvedValueOnce(json([]));
      const { result, unmount } = renderHook(() => useAdminResource(config), { wrapper });
      await waitFor(() => expect(result.current.state.status).toBe("ready"));
      fetchMock.mockResolvedValueOnce(problem(412));
      fetchMock.mockResolvedValueOnce(json([]));
      let outcome: unknown;
      await act(async () => {
        outcome = await result.current.update("1", { name: "x" }, '"1"');
      });
      expect(outcome).toEqual({ kind: "conflict" });
      expect(calls()).toEqual(expected);
      unmount();
    }
  });

  it("reads the details with the ETag header when the config asks for it", async () => {
    fetchMock.mockResolvedValue(json({ id: "1", name: "A" }, 200, { ETag: '"4"' }));
    const { result } = renderHook(() => useAdminResourceApi({ ...base, etagFromHeader: true }), {
      wrapper,
    });
    expect(await result.current.get("1")).toEqual({ id: "1", name: "A", etag: '"4"' });
  });

  it("keeps the etag of the body when the response has no ETag header", async () => {
    fetchMock.mockResolvedValue(json({ id: "1", name: "A", etag: '"3"' }));
    const { result } = renderHook(() => useAdminResourceApi({ ...base, etagFromHeader: true }), {
      wrapper,
    });
    expect(await result.current.get("1")).toEqual({ id: "1", name: "A", etag: '"3"' });
  });
});

describe("requireBlocker", () => {
  const refused = (code: string, blockedBy?: { type: string; id: string; label: string }) =>
    ({ kind: "refused", code, count: 0, names: [] as string[], blockedBy }) as const;

  it("turns a refused reactivation without a blocker into a failure", () => {
    expect(requireBlocker(refused("reactivationBlocked"))).toEqual({ kind: "failed" });
  });

  it("keeps everything else", () => {
    const blocked = refused("reactivationBlocked", { type: "taxRate", id: "t", label: "19 %" });
    expect(requireBlocker(blocked)).toBe(blocked);
    expect(requireBlocker(refused("inUse"))).toEqual(refused("inUse"));
    expect(requireBlocker({ kind: "saved" })).toEqual({ kind: "saved" });
  });
});
