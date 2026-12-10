import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { at, json, notFound, plainUser, renderAt, text } from "../detailsTestUtils";

// Contract (specs/003-tax-accounts-categories/contracts/ui-routes.md, "Details pages"):
//   /admin/steuersaetze/:id: BackLink first, h1 "20 %" (+ "Deaktiviert" badge), Status, the stamps
//   group, "Erlöskonten mit diesem Steuersatz" links (+ badge) or "Keine.", the expanded history.
//   Actions: deactivate/reactivate and delete only, never edit.

// formatPercentage puts a no-break space before the percent sign.
const P20 = "20\u00a0%";
const id = "00000000-0000-0000-0000-0000000000a1";
const accountA = {
  id: "a-1",
  accountNumber: 4020,
  kind: "proceeds",
  name: "Erlöse 20 %",
  isActive: true,
};
const accountB = { id: "a-2", accountNumber: 4010, kind: "proceeds", name: "Alt", isActive: false };
const rate = {
  id,
  percentage: 20,
  isActive: true,
  proceedsAccountCount: 2,
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
  proceedsAccounts: [accountA, accountB],
};
const history = [
  {
    id: 2,
    event: "Deactivated",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    changes: [{ field: "isActive", old: true, new: false }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [
      { field: "percentage", old: null, new: 20 },
      { field: "isActive", old: null, new: true },
    ],
  },
];

const fetchMock = vi.fn();
const calls = (method: string) =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === method);

function serve(overrides: { detail?: () => Response; list?: () => Response } = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (init?.method && init.method !== "GET")
      return Promise.resolve(new Response(null, { status: 204 }));
    if (url === "/api/tax-rates") return Promise.resolve(overrides.list?.() ?? json(200, [rate]));
    if (url === `/api/tax-rates/${id}`)
      return Promise.resolve(overrides.detail?.() ?? json(200, rate, { ETag: '"2"' }));
    if (url === `/api/tax-rates/${id}/history`) return Promise.resolve(json(200, history));
    return Promise.resolve(notFound());
  });
}

describe("Tax rate details page (US5)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the back link first, the heading, the fields, the related accounts and the history", async () => {
    serve();
    renderAt(`/admin/steuersaetze/${id}`);

    const h1 = await screen.findByRole("heading", { level: 1, name: P20 });
    expect(text(h1)).toBe("20 %");
    const main = screen.getByRole("main");
    expect(main.querySelector("a, h1")?.tagName).toBe("A");
    expect(within(main).getAllByRole("link")[0]!.textContent).toContain(t("common.back"));
    expect(screen.getAllByRole("term").map(text)).toEqual([
      t("common.status"),
      t("common.details.created"),
      t("common.details.lastChanged"),
    ]);
    expect(screen.getAllByRole("definition").map(text)).toEqual([
      t("common.status.active"),
      "01.03.2026, 09:00 von Erika Muster",
      "04.03.2026, 14:05 von Max Beispiel",
    ]);
    await waitFor(() => expect(document.title).toBe(`${P20} – KILIAN`));

    const related = screen
      .getByRole("heading", { level: 2, name: t("taxRates.related.heading") })
      .closest("section")!;
    const items = within(related).getAllByRole("listitem");
    expect(items.map(text)).toEqual([
      "4020 – Erlöse 20 %",
      `4010 – Alt ${t("common.status.inactive")}`,
    ]);
    expect(within(items[0]!).getByRole("link").getAttribute("href")).toBe("/admin/konten/a-1");

    const heading = screen.getByRole("heading", { level: 2, name: t("common.history.title") });
    const rows = await within(heading.closest("section")!).findAllByRole("listitem");
    expect(rows.map((row) => Array.from(row.children).map(text))).toEqual([
      [
        "04.03.2026, 14:05 · Deaktiviert von Max Beispiel",
        `Status: ${t("common.status.active")} → ${t("common.status.inactive")}`,
      ],
      [
        "01.03.2026, 09:00 · Angelegt von Erika Muster",
        "Steuersatz: 20 %",
        `Status: ${t("common.status.active")}`,
      ],
    ]);
  });

  it("marks a deactivated rate with text and offers reactivate", async () => {
    serve({ detail: () => json(200, { ...rate, isActive: false }, { ETag: '"2"' }) });
    renderAt(`/admin/steuersaetze/${id}`);

    const h1 = await screen.findByRole("heading", { level: 1, name: new RegExp("^20\\s%") });
    expect(text(h1)).toBe(`20 % ${t("common.status.inactive")}`);
    expect(screen.getAllByRole("definition").map(text)[0]).toBe(t("common.status.inactive"));
    expect(
      screen.getByRole("button", { name: t("taxRates.action.reactivate.label", { name: P20 }) }),
    ).toBeTruthy();
  });

  it("shows 'Keine.' without related accounts", async () => {
    serve({ detail: () => json(200, { ...rate, proceedsAccountCount: 0, proceedsAccounts: [] }) });
    renderAt(`/admin/steuersaetze/${id}`);
    const related = (
      await screen.findByRole("heading", { level: 2, name: t("taxRates.related.heading") })
    ).closest("section")!;
    expect(text(related)).toContain(t("common.none"));
  });

  it("offers deactivate and delete but never edit", async () => {
    serve();
    renderAt(`/admin/steuersaetze/${id}`);
    await screen.findByRole("heading", { level: 1, name: P20 });
    expect(
      screen.getByRole("button", { name: t("taxRates.action.deactivate.label", { name: P20 }) }),
    ).toBeTruthy();
    expect(
      screen.getByRole("button", { name: t("taxRates.action.delete.label", { name: P20 }) }),
    ).toBeTruthy();
    expect(screen.queryByRole("button", { name: /bearbeiten/i })).toBeNull();
  });

  it("deactivates after confirmation with If-Match and refreshes the page", async () => {
    let current: Record<string, unknown> = rate;
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === `/api/tax-rates/${id}/active` && init?.method === "PUT") {
        current = { ...rate, isActive: false, etag: '"3"' };
        return Promise.resolve(json(200, current, { ETag: '"3"' }));
      }
      if (url === `/api/tax-rates/${id}`) return Promise.resolve(json(200, current));
      if (url === `/api/tax-rates/${id}/history`) return Promise.resolve(json(200, history));
      return Promise.resolve(notFound());
    });
    renderAt(`/admin/steuersaetze/${id}`);

    await userEvent.click(
      await screen.findByRole("button", {
        name: t("taxRates.action.deactivate.label", { name: P20 }),
      }),
    );
    const dialog = await screen.findByRole("alertdialog");
    expect(calls("PUT")).toHaveLength(0);
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("taxRates.deactivate.confirm") }),
    );

    expect(await screen.findByText(t("taxRates.deactivated", { name: "20 %" }))).toBeTruthy();
    const [, init] = calls("PUT")[0] as [string, RequestInit];
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"2"');
    expect(
      await screen.findByRole("button", {
        name: t("taxRates.action.reactivate.label", { name: P20 }),
      }),
    ).toBeTruthy();
  });

  it("deletes after confirmation and returns to the list with the status message", async () => {
    serve();
    const router = renderAt(`/admin/steuersaetze/${id}`);

    await userEvent.click(
      await screen.findByRole("button", {
        name: t("taxRates.action.delete.label", { name: P20 }),
      }),
    );
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("taxRates.delete.confirm") }),
    );

    expect(
      await screen.findByRole("heading", { level: 1, name: t("taxRates.title") }),
    ).toBeTruthy();
    expect(router.state.location.pathname).toBe("/admin/steuersaetze");
    expect(await screen.findByText(t("taxRates.deleted", { name: "20 %" }))).toBeTruthy();
    await waitFor(() => expect(router.state.location.state).toBeNull());
  });

  it("shows the in-use message when the rate is still used", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === `/api/tax-rates/${id}` && init?.method === "DELETE")
        return Promise.resolve(json(409, { status: 409, code: "inUse", count: 2 }));
      if (url === `/api/tax-rates/${id}`) return Promise.resolve(json(200, rate));
      if (url === `/api/tax-rates/${id}/history`) return Promise.resolve(json(200, history));
      return Promise.resolve(notFound());
    });
    renderAt(`/admin/steuersaetze/${id}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("taxRates.action.delete.label", { name: P20 }),
      }),
    );
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("taxRates.delete.confirm"),
      }),
    );
    expect(await screen.findByText(t("taxRates.inUse.other", { count: 2 }))).toBeTruthy();
  });

  it("shows the gone message with the back link on 404", async () => {
    serve({ detail: notFound });
    renderAt(`/admin/steuersaetze/${id}`);
    expect(await screen.findByText(t("taxRates.details.gone"))).toBeTruthy();
    expect(screen.getByRole("link", { name: t("common.back") }).getAttribute("href")).toBe(
      "/admin/steuersaetze",
    );
    await waitFor(() => expect(document.title).toBe(`${t("taxRates.details.title")} – KILIAN`));
  });

  it("shows the forbidden page for Users and sends no data request", async () => {
    serve();
    renderAt(`/admin/steuersaetze/${id}`, plainUser);
    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/tax"))).toHaveLength(
      0,
    );
  });

  it("is reached by the name link in the list and keeps the sidebar link current", async () => {
    serve();
    const router = renderAt("/admin/steuersaetze");
    await userEvent.click(await screen.findByRole("link", { name: P20 }));
    expect(await screen.findByRole("heading", { level: 1, name: P20 })).toBeTruthy();
    expect(router.state.location.pathname).toBe(`/admin/steuersaetze/${id}`);
    const current = screen
      .getAllByRole("link", { current: "page" })
      .map((a) => a.getAttribute("href"));
    expect(current).toContain("/admin/steuersaetze");
    await userEvent.click(screen.getByRole("link", { name: t("common.back") }));
    expect(router.state.location.pathname).toBe("/admin/steuersaetze");
  });

  it("has no axe violations", async () => {
    serve();
    renderAt(`/admin/steuersaetze/${id}`);
    await screen.findByText(t("common.history.event.Created"));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations in the gone state", async () => {
    serve({ detail: notFound });
    renderAt(`/admin/steuersaetze/${id}`);
    await screen.findByText(t("taxRates.details.gone"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
