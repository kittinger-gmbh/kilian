import type { AccountInfo } from "@azure/msal-browser";
import { renderHook } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useResourceApi } from "../../../src/api/useResourceApi";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";

const account = { homeAccountId: "h" } as AccountInfo;

function wrapper({ children }: { children: ReactNode }) {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient;
  return (
    <AuthContext.Provider
      value={{ client, account, scopes: ["s"], onSessionExpired: vi.fn() } as never}
    >
      {children}
    </AuthContext.Provider>
  );
}

function problem(status: number, body: Record<string, unknown> = {}): Response {
  return new Response(JSON.stringify({ status, traceId: "t", ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });
}

describe("useResourceApi", () => {
  const fetchMock = vi.fn();
  beforeEach(() => vi.stubGlobal("fetch", fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  const remove = (refusals?: readonly string[]) =>
    renderHook(() => useResourceApi("/api/things", refusals), { wrapper }).result.current.remove(
      "1",
      '"e"',
    );

  it("maps a listed 409 code to a refused result with its detail", async () => {
    fetchMock.mockResolvedValue(
      problem(409, { code: "hasStock", count: 2, stockTotal: 5, names: ["A"] }),
    );
    expect(await remove(["hasStock"])).toEqual({
      kind: "refused",
      code: "hasStock",
      count: 2,
      names: ["A"],
      stockTotal: 5,
      blockedBy: undefined,
    });
  });

  it("defaults count and names, and keeps blockedBy", async () => {
    const blockedBy = { type: "taxRate", id: "x", label: "19 %" };
    fetchMock.mockResolvedValue(problem(409, { code: "reactivationBlocked", blockedBy }));
    expect(await remove(["reactivationBlocked"])).toMatchObject({
      kind: "refused",
      code: "reactivationBlocked",
      count: 0,
      names: [],
      blockedBy,
    });
  });

  it("treats a 409 code the caller did not list as failed", async () => {
    fetchMock.mockResolvedValue(problem(409, { code: "inUse", count: 1 }));
    expect(await remove(["hasStock"])).toEqual({ kind: "failed" });
    expect(await remove()).toEqual({ kind: "failed" });
  });

  it("maps 412 and 404", async () => {
    fetchMock.mockResolvedValueOnce(problem(412));
    expect(await remove()).toEqual({ kind: "conflict" });
    fetchMock.mockResolvedValueOnce(problem(404));
    expect(await remove()).toEqual({ kind: "gone" });
  });
});
