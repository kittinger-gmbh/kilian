import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { at, json, notFound, plainUser, renderAt, text } from "../detailsTestUtils";

// Contract (specs/003-tax-accounts-categories/contracts/ui-routes.md, "Details pages"):
//   /admin/erloeskonten/:id: h1 "4020 – Erlöse 20 %", Status, Steuersatz (link + badge), the stamps,
//   "Kategorien mit diesem Erlöskonto" (display names), edit / status / delete actions, history.

const id = "00000000-0000-0000-0000-0000000000b1";
const label = "4020 – Erlöse 20 %";
const account = {
  id,
  accountNumber: 4020,
  name: "Erlöse 20 %",
  taxRate: { id: "r-1", percentage: 20, isActive: true },
  isActive: true,
  categoryCount: 2,
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
  categories: [
    { id: "c-1", displayName: "Weihnachten | Kerzen", isActive: true },
    { id: "c-2", displayName: "Ostern", isActive: false },
  ],
};
const history = [
  {
    id: 2,
    event: "Changed",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    changes: [{ field: "name", old: "Erlöse", new: "Erlöse 20 %" }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [
      { field: "accountNumber", old: null, new: 4020 },
      { field: "name", old: null, new: "Erlöse" },
      { field: "taxRate", old: null, new: { id: "r-1", percentage: 20 } },
      { field: "isActive", old: null, new: true },
    ],
  },
];

const fetchMock = vi.fn();
const calls = (method: string) =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === method);

function serve(overrides: { detail?: () => Response } = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (init?.method && init.method !== "GET")
      return Promise.resolve(new Response(null, { status: 204 }));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, [account]));
    if (url === "/api/tax-rates") return Promise.resolve(json(200, []));
    if (url === `/api/proceeds-accounts/${id}`)
      return Promise.resolve(overrides.detail?.() ?? json(200, account, { ETag: '"2"' }));
    if (url === `/api/proceeds-accounts/${id}/history`) return Promise.resolve(json(200, history));
    return Promise.resolve(notFound());
  });
}

const heading = () => screen.findByRole("heading", { level: 1, name: new RegExp("^4020") });

describe("Proceeds account details page (US5)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the back link first, the heading, the fields, the categories and the history", async () => {
    serve();
    renderAt(`/admin/erloeskonten/${id}`);

    expect(text(await heading())).toBe(label);
    const main = screen.getByRole("main");
    expect(within(main).getAllByRole("link")[0]!.textContent).toContain(t("common.back"));
    expect(screen.getAllByRole("term").map(text)).toEqual([
      t("common.status"),
      t("proceedsAccounts.column.taxRate"),
      t("common.details.created"),
      t("common.details.lastChanged"),
    ]);
    const definitions = screen.getAllByRole("definition").map(text);
    expect(definitions[0]).toBe(t("common.status.active"));
    expect(definitions[1]).toBe("20 %");
    expect(definitions.slice(2)).toEqual([
      "01.03.2026, 09:00 von Erika Muster",
      "04.03.2026, 14:05 von Max Beispiel",
    ]);
    const rateLink = within(screen.getAllByRole("definition")[1]!).getByRole("link");
    expect(rateLink.getAttribute("href")).toBe("/admin/steuersaetze/r-1");
    await waitFor(() => expect(document.title).toBe(`${label} – KILIAN`));

    const related = screen
      .getByRole("heading", { level: 2, name: t("proceedsAccounts.related.heading") })
      .closest("section")!;
    const items = within(related).getAllByRole("listitem");
    expect(items.map(text)).toEqual([
      "Weihnachten | Kerzen",
      `Ostern ${t("common.status.inactive")}`,
    ]);
    expect(within(items[0]!).getByRole("link").getAttribute("href")).toBe("/admin/kategorien/c-1");

    const historyHeading = screen.getByRole("heading", {
      level: 2,
      name: t("common.history.title"),
    });
    const rows = await within(historyHeading.closest("section")!).findAllByRole("listitem");
    expect(rows.map((row) => Array.from(row.children).map(text))).toEqual([
      ["04.03.2026, 14:05 · Geändert von Max Beispiel", "Name: Erlöse → Erlöse 20 %"],
      [
        "01.03.2026, 09:00 · Angelegt von Erika Muster",
        "Kontonummer: 4020",
        "Name: Erlöse",
        "Steuersatz: 20 %",
        `Status: ${t("common.status.active")}`,
      ],
    ]);
  });

  it("marks a deactivated tax rate with a badge", async () => {
    serve({
      detail: () =>
        json(
          200,
          { ...account, taxRate: { ...account.taxRate, isActive: false } },
          { ETag: '"2"' },
        ),
    });
    renderAt(`/admin/erloeskonten/${id}`);
    await heading();
    expect(text(screen.getAllByRole("definition")[1]!)).toBe(`20 % ${t("common.status.inactive")}`);
  });

  it("offers edit, status and delete actions", async () => {
    serve();
    renderAt(`/admin/erloeskonten/${id}`);
    await heading();
    for (const key of ["edit", "deactivate", "delete"] as const) {
      expect(
        screen.getByRole("button", {
          name: t(`proceedsAccounts.action.${key}.label`, { name: label }),
        }),
      ).toBeTruthy();
    }
  });

  it("shows 'Keine.' without categories", async () => {
    serve({ detail: () => json(200, { ...account, categoryCount: 0, categories: [] }) });
    renderAt(`/admin/erloeskonten/${id}`);
    const related = (
      await screen.findByRole("heading", { level: 2, name: t("proceedsAccounts.related.heading") })
    ).closest("section")!;
    expect(text(related)).toContain(t("common.none"));
  });

  it("shows the inactive heading badge and offers reactivate", async () => {
    serve({ detail: () => json(200, { ...account, isActive: false }) });
    renderAt(`/admin/erloeskonten/${id}`);
    expect(text(await heading())).toBe(`${label} ${t("common.status.inactive")}`);
    expect(
      screen.getByRole("button", {
        name: t("proceedsAccounts.action.reactivate.label", { name: label }),
      }),
    ).toBeTruthy();
  });

  it("edits the name in the dialog with If-Match and refreshes", async () => {
    let current: Record<string, unknown> = account;
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === `/api/proceeds-accounts/${id}` && init?.method === "PUT") {
        current = { ...account, name: "Erlöse neu", etag: '"3"' };
        return Promise.resolve(json(200, current, { ETag: '"3"' }));
      }
      if (url === `/api/proceeds-accounts/${id}`) return Promise.resolve(json(200, current));
      if (url === `/api/proceeds-accounts/${id}/history`)
        return Promise.resolve(json(200, history));
      return Promise.resolve(notFound());
    });
    renderAt(`/admin/erloeskonten/${id}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("proceedsAccounts.action.edit.label", { name: label }),
      }),
    );
    const dialog = await screen.findByRole("dialog");
    const input = await within(dialog).findByLabelText(t("proceedsAccounts.form.name"));
    await userEvent.clear(input);
    await userEvent.type(input, "Erlöse neu");
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("proceedsAccounts.form.save") }),
    );

    expect(
      await screen.findByText(t("proceedsAccounts.saved", { name: "4020 – Erlöse neu" })),
    ).toBeTruthy();
    const [, init] = calls("PUT")[0] as [string, RequestInit];
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"2"');
    expect(
      await screen.findByRole("heading", { level: 1, name: "4020 – Erlöse neu" }),
    ).toBeTruthy();
  });

  it("deactivates after confirmation", async () => {
    let current: Record<string, unknown> = account;
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === `/api/proceeds-accounts/${id}/active` && init?.method === "PUT") {
        current = { ...account, isActive: false, etag: '"3"' };
        return Promise.resolve(json(200, current, { ETag: '"3"' }));
      }
      if (url === `/api/proceeds-accounts/${id}`) return Promise.resolve(json(200, current));
      if (url === `/api/proceeds-accounts/${id}/history`)
        return Promise.resolve(json(200, history));
      return Promise.resolve(notFound());
    });
    renderAt(`/admin/erloeskonten/${id}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("proceedsAccounts.action.deactivate.label", { name: label }),
      }),
    );
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("proceedsAccounts.deactivate.confirm"),
      }),
    );
    expect(
      await screen.findByText(t("proceedsAccounts.deactivated", { name: label })),
    ).toBeTruthy();
    expect(
      await screen.findByRole("button", {
        name: t("proceedsAccounts.action.reactivate.label", { name: label }),
      }),
    ).toBeTruthy();
  });

  it("links the blocking tax rate when reactivation is refused", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === `/api/proceeds-accounts/${id}/active` && init?.method === "PUT")
        return Promise.resolve(
          json(409, {
            status: 409,
            code: "reactivationBlocked",
            blockedBy: { type: "taxRate", id: "r-1", label: "20 %" },
          }),
        );
      if (url === `/api/proceeds-accounts/${id}`)
        return Promise.resolve(json(200, { ...account, isActive: false }));
      if (url === `/api/proceeds-accounts/${id}/history`)
        return Promise.resolve(json(200, history));
      return Promise.resolve(notFound());
    });
    renderAt(`/admin/erloeskonten/${id}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("proceedsAccounts.action.reactivate.label", { name: label }),
      }),
    );
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("proceedsAccounts.reactivate.confirm"),
      }),
    );
    const status = await screen.findByRole("alert");
    expect(within(status).getByRole("link", { name: "20 %" }).getAttribute("href")).toBe(
      "/admin/steuersaetze/r-1",
    );
  });

  it("deletes after confirmation and returns to the list with the status message", async () => {
    serve();
    const router = renderAt(`/admin/erloeskonten/${id}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("proceedsAccounts.action.delete.label", { name: label }),
      }),
    );
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("proceedsAccounts.delete.confirm"),
      }),
    );
    expect(
      await screen.findByRole("heading", { level: 1, name: t("proceedsAccounts.title") }),
    ).toBeTruthy();
    expect(router.state.location.pathname).toBe("/admin/erloeskonten");
    expect(await screen.findByText(t("proceedsAccounts.deleted", { name: label }))).toBeTruthy();
    await waitFor(() => expect(router.state.location.state).toBeNull());
  });

  it("shows the gone message with the back link on 404", async () => {
    serve({ detail: notFound });
    renderAt(`/admin/erloeskonten/${id}`);
    expect(await screen.findByText(t("proceedsAccounts.details.gone"))).toBeTruthy();
    expect(screen.getByRole("link", { name: t("common.back") }).getAttribute("href")).toBe(
      "/admin/erloeskonten",
    );
  });

  it("shows the forbidden page for Users and sends no data request", async () => {
    serve();
    renderAt(`/admin/erloeskonten/${id}`, plainUser);
    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(
      fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/proceeds")),
    ).toHaveLength(0);
  });

  it("is reached by the name link in the list", async () => {
    serve();
    const router = renderAt("/admin/erloeskonten");
    await userEvent.click(await screen.findByRole("link", { name: label }));
    expect(await heading()).toBeTruthy();
    expect(router.state.location.pathname).toBe(`/admin/erloeskonten/${id}`);
    expect(
      screen.getAllByRole("link", { current: "page" }).map((a) => a.getAttribute("href")),
    ).toContain("/admin/erloeskonten");
  });

  it("has no axe violations", async () => {
    serve();
    renderAt(`/admin/erloeskonten/${id}`);
    await screen.findByText(t("common.history.event.Created"));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations in the gone state", async () => {
    serve({ detail: notFound });
    renderAt(`/admin/erloeskonten/${id}`);
    await screen.findByText(t("proceedsAccounts.details.gone"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
