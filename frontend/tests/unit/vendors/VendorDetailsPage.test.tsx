import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { RouterProvider, createMemoryRouter } from "react-router";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import { routes } from "../../../src/routes";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// Contract (specs/002-vendor-management/contracts/ui-routes.md, "Vendor details page"):
//   - /admin/lieferanten/:id shows the vendor: back link, h1 with the name (+ badge when inactive,
//     the name is NOT repeated in the data block), the row action buttons (edit, deactivate or
//     reactivate, delete), a <dl> (Kalkulation, Status), a group without a heading (aria-label
//     "Angelegt und zuletzt geändert") with a <dl> (Angelegt, Zuletzt geändert) between two
//     horizontal lines, and the expanded history (h2 "Verlauf") loaded on page load; one <li> per
//     entry, one line per changed field.
//   - Users get the forbidden page and no vendor request; 404 shows the gone text and the back link.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const admin: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};
const id = "00000000-0000-0000-0000-0000000000a1";
const at = (day: number, hour: number, minute: number) =>
  new Date(2026, 2, day, hour, minute).toISOString();
const vendor = {
  id,
  name: "PapierHaus",
  calculationFactor: 2.8,
  isActive: true,
  etag: '"2"',
  activeArticleCount: 4,
};
const withStamps = {
  ...vendor,
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
};
const history = [
  {
    id: 2,
    event: "Changed",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    changes: [
      { field: "name", old: "Papierhaus", new: "PapierHaus" },
      { field: "calculationFactor", old: 2.5, new: 2.8 },
    ],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [
      { field: "name", old: null, new: "Papierhaus" },
      { field: "calculationFactor", old: null, new: 2.5 },
      { field: "isActive", old: null, new: true },
    ],
  },
];

const fetchMock = vi.fn();
const text = (element: Element) => (element.textContent ?? "").replace(/\s+/g, " ").trim();
const json = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
const vendorCalls = () =>
  fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/vendors"));

function serve(overrides: { detail?: () => Response; history?: () => Response } = {}) {
  fetchMock.mockImplementation((url: string) => {
    if (url === "/api/vendors") return Promise.resolve(json(200, [vendor]));
    if (url === `/api/vendors/${id}`)
      return Promise.resolve(overrides.detail?.() ?? json(200, withStamps, { ETag: '"2"' }));
    if (url === `/api/vendors/${id}/history`)
      return Promise.resolve(overrides.history?.() ?? json(200, history));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderAt(path: string, user: CurrentUser = admin) {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    logoutRedirect: vi.fn(),
  } as unknown as AuthClient;
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <RouterProvider router={router} />
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
  return router;
}

describe("Vendor details page (US5)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the name, the fields and the expanded history with one line per changed field", async () => {
    serve();
    renderAt(`/admin/lieferanten/${id}`);

    expect(await screen.findByRole("heading", { level: 1, name: "PapierHaus" })).toBeTruthy();
    expect(screen.queryByText(t("vendors.status.inactive"), { selector: "span" })).toBeNull();
    expect(screen.getAllByRole("term").map(text)).toEqual([
      t("vendors.column.factor"),
      t("vendors.column.activeArticles"),
      t("vendors.details.status"),
      t("vendors.details.created"),
      t("vendors.details.lastChanged"),
    ]);
    expect(screen.getAllByRole("definition").map(text)).toEqual([
      "2,80",
      "4",
      "Aktiv",
      "01.03.2026, 09:00 von Erika Muster",
      "04.03.2026, 14:05 von Max Beispiel",
    ]);
    // Only the history is an h2; the created/last-changed group has no heading.
    expect(screen.getAllByRole("heading", { level: 2 }).map(text)).toEqual([
      t("common.history.title"),
    ]);
    // Order: data block, created/last changed group, history.
    const dataList = screen.getByText(t("vendors.details.status"), { selector: "dt" });
    const stamps = screen.getByRole("group", { name: t("vendors.details.stamps") });
    const history = screen.getByRole("heading", { level: 2, name: t("common.history.title") });
    expect(
      dataList.compareDocumentPosition(stamps) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(stamps.compareDocumentPosition(history) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    // The name appears once as heading, not again in the data block.
    expect(screen.getAllByText("PapierHaus", { selector: "h1 span, dd" })).toHaveLength(1);

    const heading = screen.getByRole("heading", { level: 2, name: t("common.history.title") });
    expect(heading.closest("details")).toBeNull();
    const rows = await within(heading.closest("section")!).findAllByRole("listitem");
    expect(rows).toHaveLength(2);
    expect(Array.from(rows[0]!.children).map(text)).toEqual([
      "04.03.2026, 14:05 · Geändert von Max Beispiel",
      "Name: Papierhaus → PapierHaus",
      "Kalkulation: 2,50 → 2,80",
    ]);
    expect(Array.from(rows[1]!.children).map(text)).toEqual([
      "01.03.2026, 09:00 · Angelegt von Erika Muster",
      "Name: Papierhaus",
      "Kalkulation: 2,50",
      "Status: Aktiv",
    ]);
    expect(
      fetchMock.mock.calls.filter(([url]) => url === `/api/vendors/${id}/history`),
    ).toHaveLength(1);
    await waitFor(() => expect(document.title).toBe("PapierHaus – KILIAN"));
    expect(screen.getByRole("link", { name: t("common.back") }).getAttribute("href")).toBe(
      "/admin/lieferanten",
    );
  });

  it("refuses the deletion while articles exist and names their count", async () => {
    serve();
    const base = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "DELETE"
        ? Promise.resolve(json(409, { status: 409, traceId: "t", code: "hasArticles", count: 4 }))
        : base(url, init),
    );
    renderAt(`/admin/lieferanten/${id}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("vendors.action.delete.label", { name: "PapierHaus" }),
      }),
    );
    const dialog = await screen.findByRole("alertdialog", { name: t("vendors.delete.title") });
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("vendors.delete.confirm") }),
    );

    expect(
      await screen.findByText(t("vendors.hasArticles", { name: "PapierHaus", count: 4 })),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("heading", { level: 1, name: "PapierHaus" })).toBeTruthy();
  });

  it("marks a deactivated vendor with text", async () => {
    serve({ detail: () => json(200, { ...withStamps, isActive: false }, { ETag: '"2"' }) });
    renderAt(`/admin/lieferanten/${id}`);

    const h1 = await screen.findByRole("heading", { level: 1, name: /PapierHaus/ });
    expect(text(h1)).toBe(`PapierHaus ${t("vendors.status.inactive")}`);
    expect(screen.getAllByRole("definition").map(text)[2]).toBe(t("vendors.status.inactive"));
  });

  it("shows the loading text first", async () => {
    serve();
    renderAt(`/admin/lieferanten/${id}`);
    expect(screen.getByText(t("loading"))).toBeTruthy();
    await screen.findByRole("heading", { level: 1, name: "PapierHaus" });
  });

  it("shows the gone message with the back link on 404", async () => {
    serve({ detail: () => new Response(null, { status: 404 }) });
    renderAt(`/admin/lieferanten/${id}`);

    expect(await screen.findByText(t("vendors.details.gone"))).toBeTruthy();
    expect(screen.getByRole("link", { name: t("common.back") })).toBeTruthy();
    expect(screen.queryByRole("term")).toBeNull();
  });

  it("shows a load error and loads again on 'Erneut versuchen'", async () => {
    let first = true;
    serve({
      detail: () => {
        if (first) {
          first = false;
          throw new TypeError("offline");
        }
        return json(200, withStamps, { ETag: '"2"' });
      },
    });
    renderAt(`/admin/lieferanten/${id}`);

    await userEvent.click(await screen.findByRole("button", { name: t("error.retry") }));
    expect(await screen.findByRole("heading", { level: 1, name: "PapierHaus" })).toBeTruthy();
  });

  it("keeps the details when only the history fails and retries it", async () => {
    let first = true;
    serve({
      history: () => {
        if (first) {
          first = false;
          return new Response(null, { status: 500 });
        }
        return json(200, history);
      },
    });
    renderAt(`/admin/lieferanten/${id}`);

    expect(await screen.findByText(t("common.history.loadFailed"))).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: t("error.retry") }));
    const section = screen
      .getByRole("heading", { level: 2, name: t("common.history.title") })
      .closest("section")!;
    await waitFor(() => expect(within(section).getAllByRole("listitem")).toHaveLength(2));
  });

  it("shows the forbidden page for Users and sends no vendor request", async () => {
    serve();
    renderAt(`/admin/lieferanten/${id}`, {
      ...admin,
      role: "User",
      permissions: ["sections.start.view", "sections.articles.view"] as CurrentUser["permissions"],
    });

    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(vendorCalls()).toHaveLength(0);
  });

  it("is reached by the vendor name link in the list and keeps the sidebar link current", async () => {
    serve();
    const router = renderAt("/admin/lieferanten");

    const link = await screen.findByRole("link", { name: "PapierHaus" });
    expect(link.getAttribute("href")).toBe(`/admin/lieferanten/${id}`);
    await userEvent.click(link);

    expect(await screen.findByRole("heading", { level: 1, name: "PapierHaus" })).toBeTruthy();
    expect(router.state.location.pathname).toBe(`/admin/lieferanten/${id}`);
    const current = screen
      .getAllByRole("link", { current: "page" })
      .map((a) => a.getAttribute("href"));
    expect(current).toContain("/admin/lieferanten");
    expect(current).toContain("/admin");

    await userEvent.click(screen.getByRole("link", { name: t("common.back") }));
    expect(await screen.findByRole("heading", { level: 1, name: t("vendors.title") })).toBeTruthy();
    expect(router.state.location.pathname).toBe("/admin/lieferanten");
  });

  it("opens the edit dialog, saves and refreshes the details and the history", async () => {
    let current = { ...withStamps };
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === `/api/vendors/${id}` && init?.method === "PUT") {
        const body = JSON.parse(init.body as string) as { name: string; calculationFactor: number };
        current = { ...current, name: body.name, calculationFactor: body.calculationFactor };
        return Promise.resolve(json(200, current, { ETag: '"3"' }));
      }
      if (url === `/api/vendors/${id}`) return Promise.resolve(json(200, current, { ETag: '"2"' }));
      if (url === `/api/vendors/${id}/history`) return Promise.resolve(json(200, history));
      return Promise.resolve(new Response(null, { status: 404 }));
    });
    renderAt(`/admin/lieferanten/${id}`);

    await userEvent.click(
      await screen.findByRole("button", {
        name: t("vendors.action.edit.label", { name: "PapierHaus" }),
      }),
    );
    const dialog = await screen.findByRole("dialog", { name: t("vendors.form.editTitle") });
    const factor = await within(dialog).findByRole("textbox", { name: t("vendors.form.factor") });
    await userEvent.clear(factor);
    await userEvent.type(factor, "3");
    await userEvent.click(within(dialog).getByRole("button", { name: t("vendors.form.save") }));

    await waitFor(() => expect(screen.getAllByRole("definition").map(text)[0]).toBe("3,00"));
    expect(
      fetchMock.mock.calls.filter(([url]) => url === `/api/vendors/${id}/history`).length,
    ).toBeGreaterThanOrEqual(2);
  });

  describe("row actions", () => {
    const calls = (method: string) =>
      fetchMock.mock.calls.filter(
        ([, init]) => (init as RequestInit | undefined)?.method === method,
      );
    const button = (key: string) =>
      screen.findByRole("button", {
        name: t(key as "vendors.action.edit.label", { name: "PapierHaus" }),
      });

    it("deactivates after confirmation, sends If-Match and shows the message and the new status", async () => {
      let current: Record<string, unknown> = { ...withStamps };
      fetchMock.mockImplementation((url: string, init?: RequestInit) => {
        if (url === `/api/vendors/${id}/active` && init?.method === "PUT") {
          current = { ...current, isActive: false, etag: '"3"' };
          return Promise.resolve(json(200, current, { ETag: '"3"' }));
        }
        if (url === `/api/vendors/${id}`)
          return Promise.resolve(json(200, current, { ETag: '"2"' }));
        if (url === `/api/vendors/${id}/history`) return Promise.resolve(json(200, history));
        return Promise.resolve(new Response(null, { status: 404 }));
      });
      renderAt(`/admin/lieferanten/${id}`);

      await userEvent.click(await button("vendors.action.deactivate.label"));
      const dialog = await screen.findByRole("alertdialog");
      expect(calls("PUT")).toHaveLength(0);
      await userEvent.click(
        within(dialog).getByRole("button", { name: t("vendors.deactivate.confirm") }),
      );

      expect(
        await screen.findByText(t("vendors.deactivated", { name: "PapierHaus" })),
      ).toBeTruthy();
      const [, init] = calls("PUT")[0] as [string, RequestInit];
      expect((init.headers as Record<string, string>)["If-Match"]).toBe('"2"');
      expect(await button("vendors.action.reactivate.label")).toBeTruthy();
      expect(screen.getAllByRole("definition").map(text)[2]).toBe(t("vendors.status.inactive"));
    });

    it("offers reactivate for a deactivated vendor", async () => {
      serve({ detail: () => json(200, { ...withStamps, isActive: false }, { ETag: '"2"' }) });
      renderAt(`/admin/lieferanten/${id}`);
      expect(await button("vendors.action.reactivate.label")).toBeTruthy();
      expect(screen.queryByRole("button", { name: /deaktivieren/ })).toBeNull();
    });

    it("cancel sends nothing", async () => {
      serve();
      renderAt(`/admin/lieferanten/${id}`);
      await userEvent.click(await button("vendors.action.delete.label"));
      const dialog = await screen.findByRole("alertdialog");
      await userEvent.click(within(dialog).getByRole("button", { name: t("vendors.form.cancel") }));
      expect(calls("DELETE")).toHaveLength(0);
    });

    it("deletes after confirmation and returns to the list with the message", async () => {
      let deleted = false;
      fetchMock.mockImplementation((url: string, init?: RequestInit) => {
        if (url === `/api/vendors/${id}` && init?.method === "DELETE") {
          deleted = true;
          return Promise.resolve(new Response(null, { status: 204 }));
        }
        if (url === "/api/vendors") return Promise.resolve(json(200, deleted ? [] : [vendor]));
        if (url === `/api/vendors/${id}`)
          return Promise.resolve(json(200, withStamps, { ETag: '"2"' }));
        if (url === `/api/vendors/${id}/history`) return Promise.resolve(json(200, history));
        return Promise.resolve(new Response(null, { status: 404 }));
      });
      const router = renderAt(`/admin/lieferanten/${id}`);

      await userEvent.click(await button("vendors.action.delete.label"));
      const dialog = await screen.findByRole("alertdialog");
      await userEvent.click(
        within(dialog).getByRole("button", { name: t("vendors.delete.confirm") }),
      );

      expect(
        await screen.findByRole("heading", { level: 1, name: t("vendors.title") }),
      ).toBeTruthy();
      expect(router.state.location.pathname).toBe("/admin/lieferanten");
      expect(await screen.findByText(t("vendors.deleted", { name: "PapierHaus" }))).toBeTruthy();
      // The message is handed over once: the navigation state is cleared.
      await waitFor(() => expect(router.state.location.state).toBeNull());
    });

    it("shows the conflict on 412 and reads the vendor again", async () => {
      let first = true;
      fetchMock.mockImplementation((url: string, init?: RequestInit) => {
        if (url === `/api/vendors/${id}/active` && init?.method === "PUT")
          return Promise.resolve(json(412, { status: 412, traceId: "x" }));
        if (url === `/api/vendors/${id}`) {
          const body = first ? withStamps : { ...withStamps, calculationFactor: 4 };
          first = false;
          return Promise.resolve(json(200, body, { ETag: '"5"' }));
        }
        if (url === `/api/vendors/${id}/history`) return Promise.resolve(json(200, history));
        return Promise.resolve(new Response(null, { status: 404 }));
      });
      renderAt(`/admin/lieferanten/${id}`);

      await userEvent.click(await button("vendors.action.deactivate.label"));
      const dialog = await screen.findByRole("alertdialog");
      await userEvent.click(
        within(dialog).getByRole("button", { name: t("vendors.deactivate.confirm") }),
      );
      expect(await screen.findByText(t("vendors.conflict"))).toBeTruthy();
      await waitFor(() => expect(screen.getAllByRole("definition").map(text)[0]).toBe("4,00"));
    });

    it("goes back to the list with the gone message on 404", async () => {
      fetchMock.mockImplementation((url: string, init?: RequestInit) => {
        if (url === `/api/vendors/${id}` && init?.method === "DELETE")
          return Promise.resolve(new Response(null, { status: 404 }));
        if (url === "/api/vendors") return Promise.resolve(json(200, []));
        if (url === `/api/vendors/${id}`)
          return Promise.resolve(json(200, withStamps, { ETag: '"2"' }));
        if (url === `/api/vendors/${id}/history`) return Promise.resolve(json(200, history));
        return Promise.resolve(new Response(null, { status: 404 }));
      });
      const router = renderAt(`/admin/lieferanten/${id}`);
      await userEvent.click(await button("vendors.action.delete.label"));
      const dialog = await screen.findByRole("alertdialog");
      await userEvent.click(
        within(dialog).getByRole("button", { name: t("vendors.delete.confirm") }),
      );
      expect(await screen.findByText(t("vendors.gone"))).toBeTruthy();
      expect(router.state.location.pathname).toBe("/admin/lieferanten");
    });
  });

  it("has no axe violations (details)", async () => {
    serve();
    renderAt(`/admin/lieferanten/${id}`);
    await screen.findByRole("heading", { level: 2, name: t("common.history.title") });
    await screen.findByText(t("common.history.event.Changed"));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations in the gone state", async () => {
    serve({ detail: () => new Response(null, { status: 404 }) });
    renderAt(`/admin/lieferanten/${id}`);
    await screen.findByText(t("vendors.details.gone"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
