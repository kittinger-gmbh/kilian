import type { AccountInfo } from "@azure/msal-browser";
import { act, renderHook } from "@testing-library/react";
import type { ReactNode } from "react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AuthClient } from "../../../src/auth/authClient";
import { AuthContext } from "../../../src/auth/authContext";
import { useAdminDetails } from "../../../src/components/AdminDetailsPage";
import { useRowConfirm, type ConfirmOutcomeTexts } from "../../../src/components/AdminListPage";
import { ANY_CODE } from "../../../src/api/useResourceApi";
import { useAdminResourceApi } from "../../../src/sections/admin/useAdminResource";

const authValue = {
  client: {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
  } as unknown as AuthClient,
  account: { homeAccountId: "h" } as AccountInfo,
  scopes: ["s"],
  onSessionExpired: vi.fn(),
};
const wrapper = ({ children }: { children: ReactNode }) => (
  <AuthContext.Provider value={authValue as never}>
    <MemoryRouter>{children}</MemoryRouter>
  </AuthContext.Provider>
);

describe("useAdminDetails document title", () => {
  afterEach(() => {
    document.title = "";
  });
  const never = () => new Promise<{ etag: string; name: string }>(() => undefined);

  it("shows the fallback while the item is not loaded", () => {
    renderHook(() => useAdminDetails(never, "1", "/l", (d) => d.name, "Details"), { wrapper });
    expect(document.title).toBe("Details – KILIAN");
  });

  it("leaves the title alone without a fallback", () => {
    document.title = "before";
    renderHook(() => useAdminDetails(never, "1", "/l", (d) => d.name), { wrapper });
    expect(document.title).toBe("before");
  });
});

describe("useRowConfirm focus after gone", () => {
  const texts: ConfirmOutcomeTexts<{ id: string; etag: string; name: string }> = {
    confirm: () => ({ title: "", body: "", confirmLabel: "", tone: "danger" }),
    done: () => "",
    conflict: "",
    gone: "",
    refused: () => "",
  };
  const item = { id: "1", etag: "e", name: "n" };
  const run = async (kind: "delete" | "deactivate", goneFocus?: "delete" | "always" | "never") => {
    const focusNeighbourOf = vi.fn();
    const page = {
      setMessage: vi.fn(),
      success: vi.fn(),
      failure: vi.fn(),
      showInactive: false,
      focusNeighbourOf,
    };
    const { result } = renderHook(() =>
      useRowConfirm(page, async () => ({ kind: "gone" }), texts, goneFocus),
    );
    act(() => result.current.ask(kind, item));
    await act(() => result.current.dialogProps.onConfirm());
    return focusNeighbourOf.mock.calls.length;
  };

  it("defaults to moving focus after a delete only", async () => {
    expect(await run("delete")).toBe(1);
    expect(await run("deactivate")).toBe(0);
  });
  it("can move focus after every action or never", async () => {
    expect(await run("deactivate", "always")).toBe(1);
    expect(await run("delete", "never")).toBe(0);
  });
});

describe("refusals with ANY_CODE", () => {
  it("turns every 409 with a code into a refusal", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify({ status: 409, code: "somethingNew" }), {
        status: 409,
        headers: { "Content-Type": "application/problem+json" },
      }),
    );
    vi.stubGlobal("fetch", fetchMock);
    const { result } = renderHook(
      () => useAdminResourceApi({ base: "/api/x", refusals: [ANY_CODE] }),
      { wrapper },
    );
    expect(await result.current.remove("1", '"1"')).toMatchObject({
      kind: "refused",
      code: "somethingNew",
    });
    vi.unstubAllGlobals();
  });
});
