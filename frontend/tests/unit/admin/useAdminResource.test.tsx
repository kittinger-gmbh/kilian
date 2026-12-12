import type { AccountInfo } from "@azure/msal-browser";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { AuthClient } from "../../../src/auth/authClient";
import { AuthContext } from "../../../src/auth/authContext";
import {
  useAdminResource,
  useAdminResourceApi,
  type AdminResourceConfig,
} from "../../../src/sections/admin/useAdminResource";

const account = { homeAccountId: "h" } as AccountInfo;

const authValue = {
  client: {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient,
  account,
  scopes: ["s"],
  onSessionExpired: vi.fn(),
};

function wrapper({ children }: { children: ReactNode }) {
  return <AuthContext.Provider value={authValue as never}>{children}</AuthContext.Provider>;
}

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
const problem = (status: number, body: Record<string, unknown> = {}) =>
  new Response(JSON.stringify({ status, traceId: "t7", ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

interface Thing {
  id: string;
  name: string;
  size: number;
}
interface ThingDto {
  id: string;
  name: string;
  size: string;
}
const config: AdminResourceConfig<Thing, { thing: Thing }, ThingDto, ThingDto> = {
  base: "/api/things",
  refusals: ["inUse"],
  toItem: (dto) => ({ ...dto, size: Number(dto.size) }),
  toDetails: (dto) => ({ thing: { ...dto, size: Number(dto.size) } }),
};

const listDto = [{ id: "1", name: "A", size: "3" }];

describe("useAdminResource", () => {
  const fetchMock = vi.fn();
  beforeEach(() => vi.stubGlobal("fetch", fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  const calls = () => fetchMock.mock.calls.map(([url, init]) => `${init?.method ?? "GET"} ${url}`);

  it("loads the list and maps the rows", async () => {
    fetchMock.mockResolvedValue(json(listDto));
    const { result } = renderHook(() => useAdminResource(config), { wrapper });
    expect(result.current.state).toEqual({ status: "loading" });
    await waitFor(() =>
      expect(result.current.state).toEqual({
        status: "ready",
        items: [{ id: "1", name: "A", size: 3 }],
      }),
    );
  });

  it("shows an error with the trace id, and reload starts from loading", async () => {
    fetchMock.mockResolvedValueOnce(problem(500));
    const { result } = renderHook(() => useAdminResource(config), { wrapper });
    await waitFor(() =>
      expect(result.current.state).toEqual({ status: "error", network: false, traceId: "t7" }),
    );
    fetchMock.mockResolvedValueOnce(json(listDto));
    await act(async () => {
      void result.current.reload();
    });
    await waitFor(() => expect(result.current.state.status).toBe("ready"));
  });

  it("keeps the shown list when a refresh fails", async () => {
    fetchMock.mockResolvedValueOnce(json(listDto));
    const { result } = renderHook(() => useAdminResource(config), { wrapper });
    await waitFor(() => expect(result.current.state.status).toBe("ready"));
    fetchMock.mockResolvedValueOnce(problem(500));
    await act(() => result.current.refresh());
    expect(result.current.state.status).toBe("ready");
  });

  it("creates, maps the created row and refreshes the list", async () => {
    fetchMock.mockResolvedValueOnce(json(listDto));
    const { result } = renderHook(() => useAdminResource(config), { wrapper });
    await waitFor(() => expect(result.current.state.status).toBe("ready"));
    fetchMock.mockResolvedValueOnce(json({ id: "2", name: "B", size: "4" }, 201));
    fetchMock.mockResolvedValueOnce(json(listDto));
    let created: unknown;
    await act(async () => {
      created = await result.current.create({ name: "B" });
    });
    expect(created).toEqual({ kind: "saved", item: { id: "2", name: "B", size: 4 } });
    expect(calls()).toEqual(["GET /api/things", "POST /api/things", "GET /api/things"]);
  });

  it("reports field errors of a create as invalid and anything else as failed", async () => {
    fetchMock.mockResolvedValueOnce(json(listDto));
    const { result } = renderHook(() => useAdminResource(config), { wrapper });
    await waitFor(() => expect(result.current.state.status).toBe("ready"));
    fetchMock.mockResolvedValueOnce(problem(400, { errors: { name: ["duplicate"] } }));
    expect(await result.current.create({ name: "A" })).toEqual({
      kind: "invalid",
      errors: { name: ["duplicate"] },
    });
    fetchMock.mockResolvedValueOnce(problem(500));
    expect(await result.current.create({ name: "A" })).toEqual({ kind: "failed" });
  });

  describe("writes refresh the list after every outcome that changed it", () => {
    const setup = async () => {
      fetchMock.mockResolvedValueOnce(json(listDto));
      const hook = renderHook(() => useAdminResource(config), { wrapper });
      await waitFor(() => expect(hook.result.current.state.status).toBe("ready"));
      fetchMock.mockClear();
      return hook.result;
    };

    it.each([
      ["saved", 204, {}, "saved", true],
      ["gone", 404, {}, "gone", true],
      ["conflict", 412, {}, "conflict", false],
      ["failed", 500, {}, "failed", false],
    ])("update: %s", async (_name, status, body, kind, refreshed) => {
      const result = await setup();
      fetchMock.mockResolvedValueOnce(
        status === 204 ? new Response(null, { status }) : problem(status, body),
      );
      fetchMock.mockResolvedValue(json(listDto));
      let outcome: { kind: string } | undefined;
      await act(async () => {
        outcome = await result.current.update("1", { name: "X" }, '"e"');
      });
      expect(outcome?.kind).toBe(kind);
      expect(calls()).toEqual(
        refreshed ? ["PUT /api/things/1", "GET /api/things"] : ["PUT /api/things/1"],
      );
    });

    it.each([
      ["setActive", 204, "saved", true],
      ["setActive", 412, "conflict", true],
      ["setActive", 404, "gone", true],
      ["setActive", 500, "failed", false],
      ["remove", 204, "saved", true],
      ["remove", 412, "conflict", true],
      ["remove", 404, "gone", true],
      ["remove", 409, "refused", true],
      ["remove", 500, "failed", false],
    ] as const)("%s %i -> %s", async (method, status, kind, refreshed) => {
      const result = await setup();
      fetchMock.mockResolvedValueOnce(
        status === 204
          ? new Response(null, { status })
          : problem(status, status === 409 ? { code: "inUse", count: 2 } : {}),
      );
      fetchMock.mockResolvedValue(json(listDto));
      let outcome: { kind: string } | undefined;
      await act(async () => {
        outcome =
          method === "remove"
            ? await result.current.remove("1", '"e"')
            : await result.current.setActive("1", false, '"e"');
      });
      expect(outcome?.kind).toBe(kind);
      expect(calls().length).toBe(refreshed ? 2 : 1);
    });
  });
});

describe("useAdminResourceApi", () => {
  const fetchMock = vi.fn();
  beforeEach(() => vi.stubGlobal("fetch", fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("reads one item mapped, without loading the list", async () => {
    fetchMock.mockResolvedValue(json({ id: "1", name: "A", size: "3" }));
    const { result } = renderHook(() => useAdminResourceApi(config), { wrapper });
    expect(await result.current.get("1")).toEqual({ thing: { id: "1", name: "A", size: 3 } });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(String(fetchMock.mock.calls[0]?.[0])).toContain("/api/things/1");
  });

  it("keeps get stable across renders and writes without touching a list", async () => {
    const { result, rerender } = renderHook(() => useAdminResourceApi(config), { wrapper });
    const first = result.current.get;
    rerender();
    expect(result.current.get).toBe(first);
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    expect(await result.current.remove("1", '"e"')).toMatchObject({ kind: "saved" });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});
