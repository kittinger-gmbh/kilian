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

// Assumed contract (implemented by T063-T065):
//   - Each row has a button `vendors.action.delete.label` ("{name} löschen", visible text
//     `vendors.action.delete`), also on deactivated rows.
//   - It opens a native <dialog role="alertdialog"> named `vendors.delete.title`. The dialog contains
//     `vendors.delete.body` (naming the vendor), a "Abbrechen" button (existing key
//     `vendors.form.cancel`; there is no vendors.delete.cancel key) that has focus initially, and the
//     danger button `vendors.delete.confirm`. The danger button is marked with a class containing
//     "danger" (CSS modules keep the local name in the test build).
//   - Cancel closes the dialog without any request (no DELETE, no extra GET)
//     and returns focus to the row's delete button.
//   - Confirm sends DELETE /api/vendors/{id} with `If-Match` = the row's etag, closes the dialog,
//     announces `vendors.deleted` in the single role="status" region and reloads the list.
//   - 412 -> dialog closes, `vendors.conflict` in the live region, list reloaded.
//   - 404 -> dialog closes, `vendors.gone` in the live region, list reloaded.
//   - Network failure -> the dialog stays open and shows `vendors.saveFailed` (role="alert");
//     the user may retry.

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

const deletes = () =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === "DELETE");
const gets = () =>
  fetchMock.mock.calls.filter(
    ([, init]) => ((init as RequestInit | undefined)?.method ?? "GET") === "GET",
  );

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const match = /^\/api\/vendors\/([^/]+)$/.exec(url);
    if (match && init?.method === "DELETE") {
      const target = vendors.find((v) => v.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      if (target.activeArticleCount > 0) {
        return Promise.resolve(
          json(409, {
            status: 409,
            traceId: "t",
            code: "hasArticles",
            count: target.activeArticleCount,
          }),
        );
      }
      const ifMatch = (init.headers as Record<string, string>)["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      vendors = vendors.filter((v) => v.id !== target.id);
      return Promise.resolve(new Response(null, { status: 204 }));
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
const deleteBtn = (name: string) =>
  screen.getByRole("button", { name: t("vendors.action.delete.label", { name }) });
const statusRegion = () => screen.getByRole("status");
const alertRegion = () => screen.getByRole("alert");
const dialogOf = () => screen.findByRole("alertdialog", { name: t("vendors.delete.title") });
const cancelIn = (d: HTMLElement) =>
  within(d).getByRole("button", { name: t("vendors.form.cancel") });
const confirmIn = (d: HTMLElement) =>
  within(d).getByRole("button", { name: t("vendors.delete.confirm") });

async function openFor(name: string) {
  await screen.findByRole("row", { name: new RegExp(name) });
  await userEvent.click(deleteBtn(name));
  return dialogOf();
}

describe("VendorsPage: delete confirmation (US4)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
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
  });

  it("offers a Löschen icon button named after the vendor on every row, also deactivated ones", async () => {
    renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Alt KG/ });

    for (const name of ["Aktiv GmbH", "Bunt AG", "Alt KG"]) {
      const button = deleteBtn(name);
      // Icon-only: the accessible name and the tooltip carry the meaning, there is no visible text.
      expect(button.textContent).toBe("");
      expect(button.getAttribute("title")).toBe(t("vendors.action.delete.label", { name }));
      expect(button.querySelector("svg")?.getAttribute("aria-hidden")).toBe("true");
    }
  });

  it("opens an alertdialog with title, vendor name, irreversibility and initial focus on Abbrechen", async () => {
    renderPage();
    const dialog = await openFor("Bunt AG");

    expect(dialog.tagName).toBe("DIALOG");
    expect(dialog.getAttribute("role")).toBe("alertdialog");
    expect(within(dialog).getByText(t("vendors.delete.body", { name: "Bunt AG" }))).toBeTruthy();
    expect(dialog.textContent).toContain("Bunt AG");
    expect(dialog.textContent).toContain("nicht rückgängig");
    expect(document.activeElement).toBe(cancelIn(dialog));
    expect(confirmIn(dialog).className).toMatch(/danger/i);
    expect(cancelIn(dialog).className).not.toMatch(/danger/i);
    expect(deletes()).toHaveLength(0);
  });

  it("cancel changes nothing and returns focus to the opener", async () => {
    renderPage();
    const dialog = await openFor("Bunt AG");
    const before = fetchMock.mock.calls.length;

    await userEvent.click(cancelIn(dialog));

    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(deletes()).toHaveLength(0);
    expect(fetchMock.mock.calls.length).toBe(before);
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();
    expect(statusRegion().textContent).toBe("");
    await waitFor(() => expect(document.activeElement).toBe(deleteBtn("Bunt AG")));
  });

  it("Escape cancels like Abbrechen and returns focus to the opener", async () => {
    renderPage();
    await openFor("Bunt AG");

    await userEvent.keyboard("{Escape}");

    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(deletes()).toHaveLength(0);
    await waitFor(() => expect(document.activeElement).toBe(deleteBtn("Bunt AG")));
  });

  it("confirm sends DELETE with If-Match from the row, announces vendors.deleted and refreshes the list", async () => {
    renderPage();
    const dialog = await openFor("Bunt AG");
    const before = gets().length;

    await userEvent.click(confirmIn(dialog));

    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deleted", { name: "Bunt AG" })),
    );
    expect(deletes()).toHaveLength(1);
    const [url, init] = deletes()[0] as [string, RequestInit];
    expect(url).toBe("/api/vendors/2");
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"2-v1"');
    expect(screen.queryByRole("alertdialog")).toBeNull();
    await waitFor(() => expect(gets().length).toBeGreaterThan(before));
    await waitFor(() => expect(screen.queryByRole("row", { name: /Bunt AG/ })).toBeNull());
    expect(screen.getByRole("row", { name: /Aktiv GmbH/ })).toBeTruthy();
  });

  it("the deleted vendor is also gone while the toggle is on", async () => {
    renderPage();
    const box = await toggle();
    await userEvent.click(box);
    await screen.findByRole("row", { name: /Alt KG/ });

    await userEvent.click(deleteBtn("Aktiv GmbH"));
    await userEvent.click(confirmIn(await dialogOf()));

    await waitFor(() => expect(screen.queryByRole("row", { name: /Aktiv GmbH/ })).toBeNull());
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();
    await userEvent.click(box);
    await userEvent.click(box);
    expect(screen.queryByRole("row", { name: /Aktiv GmbH/ })).toBeNull();
  });

  it("deletes a deactivated vendor", async () => {
    renderPage();
    await userEvent.click(await toggle());
    await screen.findByRole("row", { name: /Alt KG/ });

    await userEvent.click(deleteBtn("Alt KG"));
    const dialog = await dialogOf();
    expect(within(dialog).getByText(t("vendors.delete.body", { name: "Alt KG" }))).toBeTruthy();
    await userEvent.click(confirmIn(dialog));

    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deleted", { name: "Alt KG" })),
    );
    expect((deletes()[0] as [string, RequestInit])[0]).toBe("/api/vendors/3");
    await waitFor(() => expect(screen.queryByRole("row", { name: /Alt KG/ })).toBeNull());
  });

  it("shows conflict on 412 and refreshes the list", async () => {
    renderPage();
    const dialog = await openFor("Bunt AG");
    vendors[1]!.etag = '"2-v9"'; // changed elsewhere after the list was loaded
    const before = gets().length;

    await userEvent.click(confirmIn(dialog));

    await waitFor(() => expect(alertRegion().textContent).toContain(t("vendors.conflict")));
    await waitFor(() => expect(gets().length).toBeGreaterThan(before));
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(statusRegion().textContent).not.toContain(t("vendors.deleted", { name: "Bunt AG" }));
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();

    // The refreshed row carries the new ETag, so a retry succeeds.
    await userEvent.click(deleteBtn("Bunt AG"));
    await userEvent.click(confirmIn(await dialogOf()));
    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deleted", { name: "Bunt AG" })),
    );
    expect((deletes()[1]![1] as RequestInit).headers).toMatchObject({ "If-Match": '"2-v9"' });
  });

  it("shows gone on 404 and refreshes the list", async () => {
    renderPage();
    const dialog = await openFor("Bunt AG");
    vendors = vendors.filter((v) => v.id !== "2"); // deleted elsewhere
    const before = gets().length;

    await userEvent.click(confirmIn(dialog));

    await waitFor(() => expect(alertRegion().textContent).toContain(t("vendors.gone")));
    await waitFor(() => expect(gets().length).toBeGreaterThan(before));
    expect(screen.queryByRole("alertdialog")).toBeNull();
    await waitFor(() => expect(screen.queryByRole("row", { name: /Bunt AG/ })).toBeNull());
  });

  it("refuses a vendor with articles: 409 hasArticles closes the dialog, names the count and keeps the row", async () => {
    vendors[1] = vendor("2", "Bunt AG", true, 3);
    renderPage();
    const dialog = await openFor("Bunt AG");

    await userEvent.click(confirmIn(dialog));

    await waitFor(() =>
      expect(document.body.textContent).toContain(
        t("vendors.hasArticles", { name: "Bunt AG", count: 3 }),
      ),
    );
    expect(alertRegion().textContent).toContain(
      "Der Lieferant „Bunt AG“ hat noch 3 Artikel und kann nicht gelöscht werden. Sie können ihn stattdessen deaktivieren oder zuerst seine Artikel löschen.",
    );
    expect(deletes()).toHaveLength(1);
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();
    expect(statusRegion().textContent).toBe("");
  });

  it("uses the same sentence for one article", async () => {
    vendors[1] = vendor("2", "Bunt AG", true, 1);
    renderPage();
    const dialog = await openFor("Bunt AG");

    await userEvent.click(confirmIn(dialog));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "Der Lieferant „Bunt AG“ hat noch 1 Artikel und kann nicht gelöscht werden.",
      ),
    );
  });

  it("refuses a vendor in a delivery: 409 hasStockMovements closes the dialog, names the count and keeps the row", async () => {
    const base = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasStockMovements", count: 2 }),
          )
        : base(url, init),
    );
    renderPage();
    const dialog = await openFor("Bunt AG");

    await userEvent.click(confirmIn(dialog));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "Der Lieferant „Bunt AG“ kommt in 2 Lieferungen vor und kann nicht gelöscht werden.",
      ),
    );
    expect(deletes()).toHaveLength(1);
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();
    expect(statusRegion().textContent).toBe("");
  });

  it("keeps the dialog open and shows saveFailed after a network failure, then allows a retry", async () => {
    renderPage();
    const dialog = await openFor("Bunt AG");
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "DELETE" ? Promise.reject(new TypeError("offline")) : defaultImpl(url, init),
    );

    await userEvent.click(confirmIn(dialog));

    expect(await within(dialog).findByText(t("vendors.saveFailed"))).toBeTruthy();
    expect(screen.getByRole("alertdialog", { name: t("vendors.delete.title") })).toBeTruthy();
    expect(screen.getByRole("row", { name: /Bunt AG/ })).toBeTruthy();

    fetchMock.mockImplementation(defaultImpl);
    await userEvent.click(confirmIn(dialog));
    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deleted", { name: "Bunt AG" })),
    );
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("has no axe violations with the dialog open and after a deletion", async () => {
    const { container } = renderPage();
    const dialog = await openFor("Bunt AG");
    expect((await axe(container)).violations).toEqual([]);
    expect((await axe(dialog)).violations).toEqual([]);

    await userEvent.click(confirmIn(dialog));
    await waitFor(() =>
      expect(statusRegion().textContent).toContain(t("vendors.deleted", { name: "Bunt AG" })),
    );
    expect((await axe(container)).violations).toEqual([]);
  });
});
