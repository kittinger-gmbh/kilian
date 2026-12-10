import { MemoryRouter } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import VendorsPage from "../../../src/sections/admin/vendors/VendorsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// Assumed contract (implemented by T056/T057):
//   - The switch (`role="switch"`) `vendors.showInactive` sits above the table, is off on every mount and
//     is component state only (nothing is written to localStorage/sessionStorage). Toggling it filters
//     the already loaded list on the client: no request is made.
//   - While the toggle is off, deactivated vendors are not rendered at all. While it is on, they are
//     listed and carry the text badge `vendors.status.inactive` inside the Name cell, next to the name.
//     There is no Status column: the table has the columns Name, Kalkulation, Aktionen in both states.
//   - Each row has a button named `vendors.action.deactivate.label` (active vendors) or
//     `vendors.action.reactivate.label` (deactivated vendors). It sends
//     PUT /api/vendors/{id}/active with JSON body {"isActive": boolean} and `If-Match` set to the
//     row's `etag`, without any confirmation dialog, and confirms with `vendors.deactivated` /
//     `vendors.reactivated` in the status bar (`role="status"`); errors go to `role="alert"`. The list is refreshed afterwards.
//   - After a deactivation that makes the row disappear (toggle off), focus moves to the first action
//     (the edit button) of the row that took its place, or to the add button if no row is left.
//   - 412 -> `vendors.conflict` in the alert region, 404 -> `vendors.gone`; both refresh the list.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

interface Vendor {
  id: string;
  name: string;
  calculationFactor: number;
  isActive: boolean;
  etag: string;
  activeArticleCount: number;
}

const fetchMock = vi.fn();
let vendors: Vendor[];
let version: number;

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const vendor = (id: string, name: string, isActive: boolean, activeArticleCount = 0): Vendor => ({
  id,
  name,
  calculationFactor: 2.5,
  isActive,
  etag: `"${id}-v1"`,
  activeArticleCount,
});

function puts() {
  return fetchMock.mock.calls.filter(
    ([, init]) => (init as RequestInit | undefined)?.method === "PUT",
  );
}

function gets() {
  return fetchMock.mock.calls.filter(
    ([, init]) => ((init as RequestInit | undefined)?.method ?? "GET") === "GET",
  );
}

/** Fake server: lists `vendors`, applies PUT /active (honouring If-Match) and bumps the ETag. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const match = /^\/api\/vendors\/([^/]+)\/active$/.exec(url);
    if (match && init?.method === "PUT") {
      const target = vendors.find((v) => v.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      const ifMatch = (init.headers as Record<string, string>)["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      target.isActive = (JSON.parse(init.body as string) as { isActive: boolean }).isActive;
      target.etag = `"${target.id}-v${++version}"`;
      return Promise.resolve(json(200, target, { ETag: target.etag }));
    }
    if (url === "/api/vendors") return Promise.resolve(json(200, vendors));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <MemoryRouter>
          <VendorsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const toggle = () => screen.findByRole("switch", { name: t("vendors.showInactive") });
const deactivateBtn = (name: string) =>
  screen.getByRole("button", { name: t("vendors.action.deactivate.label", { name }) });
const reactivateBtn = (name: string) =>
  screen.getByRole("button", { name: t("vendors.action.reactivate.label", { name }) });
const dialogEl = () => screen.findByRole("alertdialog");
const confirmWith = async (kind: "deactivate" | "reactivate") => {
  const dlg = await dialogEl();
  await userEvent.click(within(dlg).getByRole("button", { name: t(`vendors.${kind}.confirm`) }));
};
const deactivate = async (name: string) => {
  await userEvent.click(deactivateBtn(name));
  await confirmWith("deactivate");
};
const reactivate = async (name: string) => {
  await userEvent.click(reactivateBtn(name));
  await confirmWith("reactivate");
};
const editBtn = (name: string) =>
  screen.getByRole("button", { name: t("vendors.action.edit.label", { name }) });
const statusRegion = () => screen.getByRole("status");
const alertRegion = () => screen.getByRole("alert");

describe("VendorsPage: deactivate and reactivate (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    vendors = [
      vendor("1", "Aktiv GmbH", true),
      vendor("2", "Bunt AG", true),
      vendor("3", "Alt KG", false),
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
    try {
      localStorage.clear();
      sessionStorage.clear();
    } catch {
      /* storage unavailable */
    }
  });

  it("shows the Aktive Artikel column between Kalkulation and Aktionen, right-aligned", async () => {
    vendors[0] = vendor("1", "Aktiv GmbH", true, 12);
    renderPage();

    const row = await screen.findByRole("row", { name: /Aktiv GmbH/ });
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      t("vendors.column.name"),
      t("vendors.column.factor"),
      t("vendors.column.activeArticles"),
      t("vendors.column.actions"),
    ]);
    const cells = within(row).getAllByRole("cell");
    expect(cells[0]!.textContent).toBe("2,50");
    expect(cells[0]!.className).toMatch(/numeric/);
    expect(cells[1]!.textContent).toBe("12");
    expect(cells[1]!.className).toMatch(/numeric/);
    expect(cells[1]!.getAttribute("data-label")).toBe(t("vendors.column.activeArticles"));
  });

  it("has the toggle off by default and lists only active vendors with four columns", async () => {
    renderPage();

    expect(((await toggle()) as HTMLInputElement).checked).toBe(false);
    await screen.findByRole("row", { name: /Aktiv GmbH/ });
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();
    expect(screen.queryByText("Alt KG")).toBeNull();
    expect(screen.queryByRole("columnheader", { name: "Status" })).toBeNull();
    expect(screen.getAllByRole("columnheader")).toHaveLength(4);
    expect(screen.queryByText(t("vendors.status.inactive"))).toBeNull();
  });

  it("shows and hides deactivated vendors without a further request", async () => {
    renderPage();
    const box = await toggle();
    await screen.findByRole("table");
    const before = gets().length;
    const headers = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
    expect(headers()).toEqual(["Name", "Kalkulation", "Aktive Artikel", "Aktionen"]);

    await userEvent.click(box);
    const row = await screen.findByRole("row", { name: /Alt KG/ });
    expect(within(row).getByText(t("vendors.status.inactive"))).toBeTruthy();
    expect(screen.queryByRole("columnheader", { name: "Status" })).toBeNull();
    expect(headers()).toEqual(["Name", "Kalkulation", "Aktive Artikel", "Aktionen"]);
    expect(row.querySelectorAll("th, td")).toHaveLength(4);

    await userEvent.click(box);
    expect(screen.queryByText("Alt KG")).toBeNull();
    expect(headers()).toEqual(["Name", "Kalkulation", "Aktive Artikel", "Aktionen"]);
    expect(gets()).toHaveLength(before);
  });

  it("marks only deactivated rows with the text badge while the toggle is on", async () => {
    renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Alt KG/ });

    expect(screen.getAllByText(t("vendors.status.inactive"))).toHaveLength(1);
    const nameCell = within(screen.getByRole("row", { name: /Alt KG/ })).getByRole("rowheader");
    expect(within(nameCell).getByText("Alt KG")).toBeTruthy();
    expect(within(nameCell).getByText(t("vendors.status.inactive"))).toBeTruthy();
    expect(
      within(screen.getByRole("row", { name: /Aktiv GmbH/ })).queryByText(
        t("vendors.status.inactive"),
      ),
    ).toBeNull();
  });

  it("starts with the toggle off again on every mount and persists nothing", async () => {
    const first = renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Alt KG/ });
    first.unmount();

    renderPage();
    expect(((await toggle()) as HTMLInputElement).checked).toBe(false);
    await screen.findByRole("row", { name: /Aktiv GmbH/ });
    expect(screen.queryByText("Alt KG")).toBeNull();
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it("shows onlyInactive when all vendors are deactivated and the toggle is off", async () => {
    vendors = [vendor("3", "Alt KG", false)];
    renderPage();

    expect(await screen.findByText(t("vendors.onlyInactive"))).toBeTruthy();
    expect(screen.queryByText(t("vendors.empty"))).toBeNull();
    expect(screen.queryByRole("table")).toBeNull();
    expect(screen.getByRole("button", { name: t("vendors.add") })).toBeTruthy();

    await userEvent.click(await toggle());
    expect(await screen.findByRole("row", { name: /Alt KG/ })).toBeTruthy();
    expect(screen.queryByText(t("vendors.onlyInactive"))).toBeNull();
  });

  it("shows empty, not onlyInactive, when no vendors exist at all", async () => {
    vendors = [];
    renderPage();

    expect(await screen.findByText(t("vendors.empty"))).toBeTruthy();
    expect(screen.queryByText(t("vendors.onlyInactive"))).toBeNull();
  });

  it("offers deactivate on active and reactivate on deactivated rows, named after the vendor", async () => {
    renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Alt KG/ });

    expect(deactivateBtn("Aktiv GmbH")).toBeTruthy();
    expect(reactivateBtn("Alt KG")).toBeTruthy();
    expect(
      screen.queryByRole("button", {
        name: t("vendors.action.reactivate.label", { name: "Bunt AG" }),
      }),
    ).toBeNull();
    expect(
      screen.queryByRole("button", {
        name: t("vendors.action.deactivate.label", { name: "Alt KG" }),
      }),
    ).toBeNull();
  });

  it("asks for confirmation with the effect before deactivating; cancel sends nothing", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Bunt AG/ });

    const button = deactivateBtn("Bunt AG");
    await userEvent.click(button);
    const dlg = await dialogEl();
    expect(within(dlg).getByText(t("vendors.deactivate.title"))).toBeTruthy();
    expect(dlg.textContent).toContain(t("vendors.deactivate.body", { name: "Bunt AG" }));
    await waitFor(() =>
      expect(document.activeElement).toBe(
        within(dlg).getByRole("button", { name: t("vendors.form.cancel") }),
      ),
    );
    expect(puts()).toHaveLength(0);

    await userEvent.click(within(dlg).getByRole("button", { name: t("vendors.form.cancel") }));
    await waitFor(() => expect(document.activeElement).toBe(button));
    expect(puts()).toHaveLength(0);
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();

    await userEvent.click(button);
    await dialogEl();
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(puts()).toHaveLength(0);
  });

  it("asks for confirmation with the effect before reactivating; cancel sends nothing", async () => {
    renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Alt KG/ });

    await userEvent.click(reactivateBtn("Alt KG"));
    const dlg = await dialogEl();
    expect(within(dlg).getByText(t("vendors.reactivate.title"))).toBeTruthy();
    expect(dlg.textContent).toContain(t("vendors.reactivate.body", { name: "Alt KG" }));
    await userEvent.click(within(dlg).getByRole("button", { name: t("vendors.form.cancel") }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(puts()).toHaveLength(0);
  });

  it("keeps the dialog open with saveFailed on a network failure", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Bunt AG/ });
    const real = fetchMock.getMockImplementation();
    fetchMock.mockImplementation((input: unknown, init?: RequestInit) =>
      init?.method === "PUT" ? Promise.reject(new TypeError("offline")) : real!(input, init),
    );

    await userEvent.click(deactivateBtn("Bunt AG"));
    await confirmWith("deactivate");

    const dlg = await dialogEl();
    await waitFor(() =>
      expect(within(dlg).getByRole("alert").textContent).toContain(t("vendors.saveFailed")),
    );
  });

  it("deactivates with PUT /active and If-Match from the row on confirm and confirms in the live region", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Bunt AG/ });

    await deactivate("Bunt AG");

    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deactivated", { name: "Bunt AG" })),
    );
    expect(screen.queryByRole("alertdialog")).toBeNull();
    const [url, init] = puts()[0] as [string, RequestInit];
    expect(url).toBe("/api/vendors/2/active");
    expect(JSON.parse(init.body as string)).toEqual({ isActive: false });
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"2-v1"');
    expect((init.headers as Record<string, string>)["Content-Type"]).toBe("application/json");
    expect(puts()).toHaveLength(1);
    expect(screen.queryByRole("row", { name: /Bunt AG/ })).toBeNull();
  });

  it("reactivates, keeps the row once the toggle is turned off and confirms", async () => {
    renderPage();
    const box = await toggle();
    await userEvent.click(box);
    await screen.findByRole("row", { name: /Alt KG/ });

    await reactivate("Alt KG");

    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.reactivated", { name: "Alt KG" })),
    );
    const [url, init] = puts()[0] as [string, RequestInit];
    expect(url).toBe("/api/vendors/3/active");
    expect(JSON.parse(init.body as string)).toEqual({ isActive: true });
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"3-v1"');
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.queryByText(t("vendors.status.inactive"), { selector: "span" })).toBeNull();

    await userEvent.click(box);
    expect(await screen.findByRole("row", { name: /Alt KG/ })).toBeTruthy();
  });

  it("keeps a deactivated row visible and marked while the toggle is on", async () => {
    renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Aktiv GmbH/ });

    await deactivate("Aktiv GmbH");

    const row = await screen.findByRole("row", { name: /Aktiv GmbH/ });
    await waitFor(() => expect(within(row).getByText(t("vendors.status.inactive"))).toBeTruthy());
    expect(reactivateBtn("Aktiv GmbH")).toBeTruthy();
  });

  it("moves focus to the next row's first action after a row disappears", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Aktiv GmbH/ });

    await deactivate("Aktiv GmbH");

    await waitFor(() => expect(screen.queryByRole("row", { name: /Aktiv GmbH/ })).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(editBtn("Bunt AG")));
  });

  it("moves focus to the add button when no row is left", async () => {
    vendors = [vendor("1", "Aktiv GmbH", true)];
    renderPage();
    await screen.findByRole("row", { name: /Aktiv GmbH/ });

    await deactivate("Aktiv GmbH");

    expect(await screen.findByText(t("vendors.onlyInactive"))).toBeTruthy();
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole("button", { name: t("vendors.add") })),
    );
  });

  it("shows conflict on 412 and refreshes the list", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Bunt AG/ });
    vendors[1]!.etag = '"2-v9"'; // changed elsewhere after the list was loaded
    const before = gets().length;

    await deactivate("Bunt AG");

    await waitFor(() => expect(alertRegion().textContent).toContain(t("vendors.conflict")));
    await waitFor(() => expect(gets().length).toBeGreaterThan(before));
    expect(vendors[1]!.isActive).toBe(true);
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();
    expect(statusRegion().textContent).not.toContain(t("vendors.deactivated", { name: "Bunt AG" }));

    // The refreshed row carries the new ETag, so a retry succeeds.
    await deactivate("Bunt AG");
    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deactivated", { name: "Bunt AG" })),
    );
    expect((puts()[1]![1] as RequestInit).headers).toMatchObject({ "If-Match": '"2-v9"' });
  });

  it("shows gone on 404 and refreshes the list", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Bunt AG/ });
    vendors = vendors.filter((v) => v.id !== "2"); // deleted elsewhere
    const before = gets().length;

    await deactivate("Bunt AG");

    await waitFor(() => expect(alertRegion().textContent).toContain(t("vendors.gone")));
    await waitFor(() => expect(gets().length).toBeGreaterThan(before));
    await waitFor(() => expect(screen.queryByRole("row", { name: /Bunt AG/ })).toBeNull());
  });

  it("has no axe violations with the toggle off, with it on and after a confirmation", async () => {
    const { container } = renderPage();
    const box = await toggle();
    await screen.findByRole("table");
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(box);
    await screen.findByRole("row", { name: /Alt KG/ });
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(reactivateBtn("Alt KG"));
    await dialogEl();
    expect((await axe(container)).violations).toEqual([]);
    await confirmWith("reactivate");
    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.reactivated", { name: "Alt KG" })),
    );
    expect((await axe(container)).violations).toEqual([]);
  });

  it("has no axe violations on the onlyInactive page", async () => {
    vendors = [vendor("3", "Alt KG", false)];
    const { container } = renderPage();
    await screen.findByText(t("vendors.onlyInactive"));
    expect((await axe(container)).violations).toEqual([]);
  });
});
