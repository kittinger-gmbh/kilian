import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { at, json, notFound, plainUser, renderAt, text } from "../detailsTestUtils";

// Contract (specs/003-tax-accounts-categories/contracts/ui-routes.md, "Details pages"):
//   /admin/kategorien/:id: h1 and browser title "Weihnachten | Kerzen – KILIAN", Erlöskonto link,
//   parent link (subcategories) or "Unterkategorien" links (parents), "Für Artikel wählbar" Ja /
//   "Nein – hat Unterkategorien", status dialog with the cascade text, cascaded history entries
//   "Ausgelöst durch: …".

const parentId = "00000000-0000-0000-0000-0000000000c1";
const childId = "00000000-0000-0000-0000-0000000000c2";
const proceedsAccount = {
  id: "a-1",
  accountNumber: 4020,
  kind: "proceeds",
  name: "Erlöse 20 %",
  isActive: true,
};
const stamps = {
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
};
const parent = {
  id: parentId,
  name: "Weihnachten",
  displayName: "Weihnachten",
  parentId: null,
  proceedsAccount,
  isActive: true,
  isLeaf: false,
  subcategoryCount: 2,
  activeArticleCount: 3,
  etag: '"p2"',
  ...stamps,
  parent: null,
  subcategories: [
    { id: childId, displayName: "Weihnachten | Kerzen", isActive: true },
    { id: "c-3", displayName: "Weihnachten | Kugeln", isActive: false },
  ],
};
const child = {
  id: childId,
  name: "Kerzen",
  displayName: "Weihnachten | Kerzen",
  parentId,
  proceedsAccount,
  isActive: true,
  isLeaf: true,
  subcategoryCount: 0,
  activeArticleCount: 2,
  etag: '"c2"',
  ...stamps,
  parent: { id: parentId, displayName: "Weihnachten", isActive: true },
  subcategories: [],
};
const history = [
  {
    id: 2,
    event: "Deactivated",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    causedBy: { id: parentId, displayName: "Weihnachten" },
    changes: [{ field: "isActive", old: true, new: false }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [
      { field: "name", old: null, new: "Kerzen" },
      { field: "parent", old: null, new: { id: parentId, name: "Weihnachten" } },
      {
        field: "proceedsAccount",
        old: null,
        new: { id: "a-1", accountNumber: 4020, kind: "proceeds", name: "Erlöse 20 %" },
      },
      { field: "isActive", old: null, new: true },
    ],
  },
];

const fetchMock = vi.fn();
const calls = (method: string) =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === method);

function serve(
  items: Record<string, unknown>,
  overrides: Partial<Record<string, () => Response>> = {},
) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (init?.method && init.method !== "GET")
      return Promise.resolve(
        overrides[`${init.method} ${url}`]?.() ?? new Response(null, { status: 204 }),
      );
    if (url === "/api/categories") return Promise.resolve(json(200, Object.values(items)));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, [proceedsAccount]));
    const match = /^\/api\/categories\/([^/]+)(\/history)?$/.exec(url);
    if (match && match[1]! in items)
      return Promise.resolve(
        match[2] ? json(200, history) : (overrides[url]?.() ?? json(200, items[match[1]!])),
      );
    return Promise.resolve(notFound());
  });
}

describe("Category details page (US5)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows a subcategory with its parent, account, selectable flag and history", async () => {
    serve({ [childId]: child, [parentId]: parent });
    renderAt(`/admin/kategorien/${childId}`);

    const h1 = await screen.findByRole("heading", { level: 1, name: "Weihnachten | Kerzen" });
    expect(text(h1)).toBe("Weihnachten | Kerzen");
    await waitFor(() => expect(document.title).toBe("Weihnachten | Kerzen – KILIAN"));
    const main = screen.getByRole("main");
    expect(within(main).getAllByRole("link")[0]!.textContent).toContain(t("common.back"));
    expect(screen.getAllByRole("term").map(text)).toEqual([
      t("common.status"),
      t("categories.details.account"),
      t("categories.details.parent"),
      t("categories.details.selectable"),
      t("categories.column.activeArticles"),
      t("common.details.created"),
      t("common.details.lastChanged"),
    ]);
    const definitions = screen.getAllByRole("definition");
    expect(text(definitions[1]!)).toBe("4020 – Erlöse 20 %");
    expect(within(definitions[1]!).getByRole("link").getAttribute("href")).toBe(
      "/admin/konten/a-1",
    );
    expect(within(definitions[2]!).getByRole("link").getAttribute("href")).toBe(
      `/admin/kategorien/${parentId}`,
    );
    expect(text(definitions[3]!)).toBe(t("categories.details.selectable.yes"));
    expect(text(definitions[4]!)).toBe("2");
    expect(
      screen.queryByRole("heading", { level: 2, name: t("categories.related.heading") }),
    ).toBeNull();

    const historyHeading = screen.getByRole("heading", {
      level: 2,
      name: t("common.history.title"),
    });
    const rows = await within(historyHeading.closest("section")!).findAllByRole("listitem");
    expect(rows.map((row) => Array.from(row.children).map(text))).toEqual([
      [
        "04.03.2026, 14:05 · Deaktiviert von Max Beispiel",
        "Ausgelöst durch: Weihnachten",
        `Status: ${t("common.status.active")} → ${t("common.status.inactive")}`,
      ],
      [
        "01.03.2026, 09:00 · Angelegt von Erika Muster",
        "Name: Kerzen",
        "Übergeordnete Kategorie: Weihnachten",
        "Erlöskonto: 4020 – Erlöse 20 %",
        `Status: ${t("common.status.active")}`,
      ],
    ]);
  });

  it("shows a parent with its subcategories and 'Nein – hat Unterkategorien'", async () => {
    serve({ [parentId]: parent, [childId]: child });
    renderAt(`/admin/kategorien/${parentId}`);
    await screen.findByRole("heading", { level: 1, name: "Weihnachten" });

    const definitions = screen.getAllByRole("definition").map(text);
    expect(definitions).toContain(t("categories.details.selectable.no"));
    expect(screen.getAllByRole("term").map(text)).not.toContain(t("categories.details.parent"));
    const related = screen
      .getByRole("heading", { level: 2, name: t("categories.related.heading") })
      .closest("section")!;
    const items = within(related).getAllByRole("listitem");
    expect(items.map(text)).toEqual([
      "Weihnachten | Kerzen",
      `Weihnachten | Kugeln ${t("common.status.inactive")}`,
    ]);
    expect(within(items[0]!).getByRole("link").getAttribute("href")).toBe(
      `/admin/kategorien/${childId}`,
    );
  });

  it("marks a deactivated account with a badge", async () => {
    serve({
      [childId]: { ...child, proceedsAccount: { ...proceedsAccount, isActive: false } },
      [parentId]: parent,
    });
    renderAt(`/admin/kategorien/${childId}`);
    await screen.findByRole("heading", { level: 1, name: "Weihnachten | Kerzen" });
    expect(text(screen.getAllByRole("definition")[1]!)).toBe(
      `4020 – Erlöse 20 % ${t("common.status.inactive")}`,
    );
  });

  it("names the family in the deactivation dialog and shows the server's count afterwards", async () => {
    serve(
      { [parentId]: parent, [childId]: child },
      {
        [`PUT /api/categories/${parentId}/active`]: () =>
          json(200, {
            changed: [
              { id: parentId, displayName: "Weihnachten", isActive: false },
              { id: childId, displayName: "Weihnachten | Kerzen", isActive: false },
            ],
          }),
      },
    );
    renderAt(`/admin/kategorien/${parentId}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("categories.action.deactivate.label", { name: "Weihnachten" }),
      }),
    );
    const dialog = await screen.findByRole("alertdialog");
    expect(text(dialog)).toContain(
      "„Weihnachten“ und ihre Unterkategorie „Kerzen“ werden deaktiviert",
    );
    expect(calls("PUT")).toHaveLength(0);
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("categories.deactivate.confirm") }),
    );
    expect(await screen.findByText("2 Kategorien deaktiviert.")).toBeTruthy();
    const [, init] = calls("PUT")[0] as [string, RequestInit];
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"p2"');
  });

  it("names the parent in the reactivation dialog of a subcategory", async () => {
    serve({
      [childId]: { ...child, isActive: false, parent: { ...child.parent, isActive: false } },
      [parentId]: parent,
    });
    renderAt(`/admin/kategorien/${childId}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("categories.action.reactivate.label", { name: "Weihnachten | Kerzen" }),
      }),
    );
    expect(text(await screen.findByRole("alertdialog"))).toContain(
      "„Weihnachten | Kerzen“ und die übergeordnete Kategorie „Weihnachten“ werden reaktiviert",
    );
  });

  it("opens the edit dialog and saves with If-Match", async () => {
    serve({ [childId]: child, [parentId]: parent });
    renderAt(`/admin/kategorien/${childId}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("categories.action.edit.label", { name: "Weihnachten | Kerzen" }),
      }),
    );
    const dialog = await screen.findByRole("dialog");
    const input = await within(dialog).findByLabelText(t("categories.form.name"));
    await userEvent.clear(input);
    await userEvent.type(input, "Lichter");
    await userEvent.click(within(dialog).getByRole("button", { name: t("categories.form.save") }));
    expect(
      await screen.findByText(t("categories.saved", { name: "Weihnachten | Lichter" })),
    ).toBeTruthy();
    const [url, init] = calls("PUT")[0] as [string, RequestInit];
    expect(url).toBe(`/api/categories/${childId}`);
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"c2"');
  });

  it("deletes after confirmation and returns to the list with the status message", async () => {
    serve({ [childId]: child, [parentId]: parent });
    const router = renderAt(`/admin/kategorien/${childId}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("categories.action.delete.label", { name: "Weihnachten | Kerzen" }),
      }),
    );
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("categories.delete.confirm"),
      }),
    );
    expect(
      await screen.findByRole("heading", { level: 1, name: t("categories.title") }),
    ).toBeTruthy();
    expect(router.state.location.pathname).toBe("/admin/kategorien");
    expect(
      await screen.findByText(t("categories.deleted", { name: "Weihnachten | Kerzen" })),
    ).toBeTruthy();
    await waitFor(() => expect(router.state.location.state).toBeNull());
  });

  it("refuses the deletion while articles exist and names their count", async () => {
    serve(
      { [childId]: child, [parentId]: parent },
      {
        [`DELETE /api/categories/${childId}`]: () =>
          json(409, { status: 409, traceId: "t", code: "hasArticles", count: 1 }),
      },
    );
    renderAt(`/admin/kategorien/${childId}`);
    await userEvent.click(
      await screen.findByRole("button", {
        name: t("categories.action.delete.label", { name: "Weihnachten | Kerzen" }),
      }),
    );
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("categories.delete.confirm"),
      }),
    );

    expect((await screen.findByRole("alert")).textContent).toContain(
      "Die Kategorie „Weihnachten | Kerzen“ hat noch 1 Artikel und kann nicht gelöscht werden.",
    );
    expect(screen.getByRole("heading", { level: 1, name: "Weihnachten | Kerzen" })).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("shows the gone message with the back link on 404", async () => {
    serve({});
    renderAt(`/admin/kategorien/${childId}`);
    expect(await screen.findByText(t("categories.details.gone"))).toBeTruthy();
    expect(screen.getByRole("link", { name: t("common.back") }).getAttribute("href")).toBe(
      "/admin/kategorien",
    );
  });

  it("shows the forbidden page for Users and sends no data request", async () => {
    serve({ [childId]: child });
    renderAt(`/admin/kategorien/${childId}`, plainUser);
    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/cat"))).toHaveLength(
      0,
    );
  });

  it("is reached by the name link in the tree", async () => {
    serve({ [parentId]: parent, [childId]: child });
    const router = renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("link", { name: "Weihnachten" }));
    expect(await screen.findByRole("heading", { level: 1, name: "Weihnachten" })).toBeTruthy();
    expect(router.state.location.pathname).toBe(`/admin/kategorien/${parentId}`);
    expect(
      screen.getAllByRole("link", { current: "page" }).map((a) => a.getAttribute("href")),
    ).toContain("/admin/kategorien");
  });

  it("has no axe violations", async () => {
    serve({ [childId]: child, [parentId]: parent });
    renderAt(`/admin/kategorien/${childId}`);
    await screen.findByText(t("common.history.event.Created"));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations in the gone state", async () => {
    serve({});
    renderAt(`/admin/kategorien/${childId}`);
    await screen.findByText(t("categories.details.gone"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
