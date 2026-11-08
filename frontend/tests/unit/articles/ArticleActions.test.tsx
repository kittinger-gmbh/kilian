import { cleanup, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, at, json, renderAt } from "../detailsTestUtils";

// Contract (specs/004-article-management/contracts/ui-routes.md, "Article list", "Article details",
// "Confirmations"; research R10):
//   - List rows (`/artikelverwaltung/artikel`), column "Aktionen": "{name} bearbeiten" (link to the edit
//     page), "{name} deaktivieren" (active rows) or "{name} reaktivieren" (deactivated rows, switch on),
//     "{name} löschen" (Admins only, `articles.delete`). Icon buttons named by their label.
//   - Details (`/artikelverwaltung/artikel/:id`): the same names in the header, "Zurück" first.
//   - Deactivate / reactivate: PUT /api/articles/{id}/active with `{ isActive }` and `If-Match` = the
//     row's ETag, after a ConfirmDialog. Delete: DELETE /api/articles/{id} with `If-Match`, 204.
//   - 412 → "Der Artikel wurde inzwischen geändert. Die aktuellen Werte werden angezeigt." and a refresh;
//     404 → "Der Artikel existiert nicht mehr." and a refresh (list) or a move to the list (details).
//   - The "Aktionen" column is 13 rem with the delete action and 9.5 rem without (class names).
//   - Focus returns to the opener after Abbrechen or Escape.
//   Texts without a key in de.ts yet are written out as the contract words them.

const LIST = "/artikelverwaltung/artikel";
const STUMPENKERZE = "0195f6a0-0000-7000-8000-000000000001";
const HALTER = "0195f6a0-0000-7000-8000-000000000002";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const base = "http://localhost";

const stamp = { at: at(1, 9, 0), by: "Erika Muster" };
const changedStamp = { at: at(4, 14, 5), by: "Max Beispiel" };

interface Row {
  id: string;
  name: string;
  vendor: { id: string; name: string; isActive: boolean };
  category: { id: string; displayName: string; isActive: boolean };
  buyingPrice: number;
  sellingPrice: number;
  isActive: boolean;
  etag: string;
}

const row = (id: string, name: string, isActive: boolean): Row => ({
  id,
  name,
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive,
  etag: '"1"',
});

const editor: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "articles.edit",
  ] as CurrentUser["permissions"],
};

const viewer: CurrentUser = {
  ...editor,
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

const conflictText = "Der Artikel wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.";
const goneText = "Der Artikel existiert nicht mehr.";

const fetchMock = vi.fn();
/** The fake server's articles; tests change them to simulate another editor. */
let rows: Row[];

const method = (init: unknown) => (init as RequestInit | undefined)?.method ?? "GET";
const requests = (verb: string, pattern: RegExp) =>
  fetchMock.mock.calls.filter(([url, init]) => method(init) === verb && pattern.test(String(url)));
const listGets = () =>
  fetchMock.mock.calls.filter(([url]) => new URL(String(url), base).pathname === "/api/articles");

/** The article as GET /api/articles/{id} returns it (ArticleDetails, no EANs in these tests). */
const details = (r: Row) => ({
  ...r,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans: [],
  created: stamp,
  lastChanged: changedStamp,
});

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname, searchParams } = new URL(url, base);
    const verb = method(init);
    const activeMatch = /^\/api\/articles\/([^/]+)\/active$/.exec(pathname);
    const itemMatch = /^\/api\/articles\/([^/]+)$/.exec(pathname);

    if (pathname === "/api/vendors")
      return Promise.resolve(
        json(200, [
          {
            id: DEKOWELT,
            name: "Dekowelt",
            calculationFactor: 2.5,
            isActive: true,
            activeArticleCount: 2,
            etag: '"v1"',
          },
        ]),
      );
    if (pathname === "/api/categories")
      return Promise.resolve(
        json(200, [
          {
            id: KERZEN,
            name: "Kerzen",
            displayName: "Weihnachten | Kerzen",
            parentId: null,
            proceedsAccount: { id: "a", accountNumber: 4020, name: "Erlöse", isActive: true },
            isActive: true,
            isLeaf: true,
            subcategoryCount: 0,
            activeArticleCount: 2,
            etag: '"c"',
          },
        ]),
      );
    if (pathname === "/api/articles") {
      const status = searchParams.get("status") ?? "active";
      const matches = rows.filter((r) => status === "all" || r.isActive);
      return Promise.resolve(
        json(200, {
          items: matches,
          page: 1,
          pageSize: 50,
          pageCount: 1,
          matchCount: matches.length,
          totalCount: rows.length,
        }),
      );
    }
    if (activeMatch && verb === "PUT") {
      const target = rows.find((r) => r.id === activeMatch[1]);
      if (!target) return Promise.resolve(new Response(null, { status: 404 }));
      if ((init?.headers as Record<string, string>)["If-Match"] !== target.etag)
        return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      target.isActive = (JSON.parse(init!.body as string) as { isActive: boolean }).isActive;
      target.etag = '"2"';
      return Promise.resolve(json(200, target, { ETag: target.etag }));
    }
    if (itemMatch && verb === "DELETE") {
      const target = rows.find((r) => r.id === itemMatch[1]);
      if (!target) return Promise.resolve(new Response(null, { status: 404 }));
      if ((init?.headers as Record<string, string>)["If-Match"] !== target.etag)
        return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      rows = rows.filter((r) => r.id !== target.id);
      return Promise.resolve(new Response(null, { status: 204 }));
    }
    if (itemMatch && verb === "GET") {
      const target = rows.find((r) => r.id === itemMatch[1]);
      if (!target) return Promise.resolve(new Response(null, { status: 404 }));
      return Promise.resolve(json(200, details(target), { ETag: target.etag }));
    }
    if (pathname.endsWith("/history")) return Promise.resolve(json(200, []));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const dialog = (title: string) => screen.findByRole("alertdialog", { name: title });
const cancelIn = (d: HTMLElement) => within(d).getByRole("button", { name: t("common.cancel") });
const actionButton = (label: string) => screen.getByRole("button", { name: label });

/** The list with the active row only; the switch shows the deactivated ones. */
function renderList(user: CurrentUser = admin) {
  return renderAt(LIST, user);
}

async function showInactive() {
  await userEvent.click(await screen.findByRole("switch", { name: t("common.showInactive") }));
}

describe("Article list: row actions (US4)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    rows = [row(STUMPENKERZE, "Stumpenkerze rot", true), row(HALTER, "Kerzenhalter alt", false)];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers edit as a link and deactivate for active rows, named after the article", async () => {
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });

    const edit = screen.getByRole("link", { name: "Stumpenkerze rot bearbeiten" });
    expect(edit.getAttribute("href")).toBe(`${LIST}/${STUMPENKERZE}/bearbeiten`);
    expect(actionButton("Stumpenkerze rot deaktivieren")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Stumpenkerze rot reaktivieren" })).toBeNull();
  });

  it("offers a print action per row with labels.print, also without articles.edit", async () => {
    const printer: CurrentUser = {
      ...viewer,
      permissions: [...viewer.permissions, "labels.print"] as CurrentUser["permissions"],
    };
    renderList(printer);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });

    expect(screen.queryByRole("link", { name: /bearbeiten/ })).toBeNull();
    await userEvent.click(actionButton("Etiketten drucken für „Stumpenkerze rot“"));
    expect(await screen.findByRole("dialog", { name: "Etiketten drucken" })).toBeTruthy();
  });

  it("sizes the Aktionen column for the print action as well", async () => {
    const adminPrinter: CurrentUser = {
      ...admin,
      permissions: [...admin.permissions, "labels.print"] as CurrentUser["permissions"],
    };
    renderList(adminPrinter);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect(
      screen.getByRole("columnheader", { name: t("common.column.actions") }).className,
    ).toMatch(/actionsWidest/);
    cleanup();

    renderList({
      ...editor,
      permissions: [...editor.permissions, "labels.print"] as CurrentUser["permissions"],
    });
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect(
      screen.getByRole("columnheader", { name: t("common.column.actions") }).className,
    ).toMatch(/actionsWide(?!st)/);
  });

  it("hides the print action without labels.print", async () => {
    renderList(editor);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect(screen.queryByRole("button", { name: /Etiketten drucken/ })).toBeNull();
  });

  it("offers reactivate for deactivated rows only while the switch shows them", async () => {
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect(screen.queryByRole("row", { name: /Kerzenhalter alt/ })).toBeNull();

    await showInactive();

    await screen.findByRole("row", { name: /Kerzenhalter alt/ });
    expect(actionButton("Kerzenhalter alt reaktivieren")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Kerzenhalter alt deaktivieren" })).toBeNull();
  });

  it("shows the delete action to Admins only and sizes the Aktionen column for it", async () => {
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect(actionButton("Stumpenkerze rot löschen")).toBeTruthy();
    expect(
      screen.getByRole("columnheader", { name: t("common.column.actions") }).className,
    ).toMatch(/actionsWide/);
    cleanup();

    renderList(editor);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect(screen.queryByRole("button", { name: "Stumpenkerze rot löschen" })).toBeNull();
    expect(
      screen.getByRole("columnheader", { name: t("common.column.actions") }).className,
    ).toMatch(/actionsNarrow/);
  });

  it("shows no row actions without articles.edit", async () => {
    renderList(viewer);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });

    expect(screen.queryByRole("link", { name: /bearbeiten/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /deaktivieren|löschen/ })).toBeNull();
  });

  it("deactivates after confirmation with If-Match and drops the row from the list", async () => {
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });

    await userEvent.click(actionButton("Stumpenkerze rot deaktivieren"));
    const d = await dialog("Artikel deaktivieren?");
    expect(d.textContent).toContain(
      "„Stumpenkerze rot“ wird deaktiviert und in der Artikelliste nur noch mit „Deaktivierte anzeigen“ angezeigt. Sie können den Artikel jederzeit wieder aktivieren.",
    );
    expect(requests("PUT", /\/active$/)).toHaveLength(0);
    await userEvent.click(within(d).getByRole("button", { name: "Deaktivieren" }));

    expect(await screen.findByText("Artikel „Stumpenkerze rot“ wurde deaktiviert.")).toBeTruthy();
    const [url, init] = requests("PUT", /\/active$/)[0] as [string, RequestInit];
    expect(url).toBe(`/api/articles/${STUMPENKERZE}/active`);
    expect(JSON.parse(init.body as string)).toEqual({ isActive: false });
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"1"');
    await waitFor(() => expect(screen.queryByRole("row", { name: /Stumpenkerze rot/ })).toBeNull());
  });

  it("cancel sends nothing and returns focus to the row's button", async () => {
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    const button = actionButton("Stumpenkerze rot deaktivieren");

    await userEvent.click(button);
    await userEvent.click(cancelIn(await dialog("Artikel deaktivieren?")));

    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(requests("PUT", /\/active$/)).toHaveLength(0);
    await waitFor(() => expect(document.activeElement).toBe(button));
  });

  it("reactivates after confirmation and says so", async () => {
    renderList();
    await showInactive();
    await screen.findByRole("row", { name: /Kerzenhalter alt/ });

    await userEvent.click(actionButton("Kerzenhalter alt reaktivieren"));
    const d = await dialog("Artikel reaktivieren?");
    expect(d.textContent).toContain("„Kerzenhalter alt“ wird wieder aktiviert.");
    await userEvent.click(within(d).getByRole("button", { name: "Reaktivieren" }));

    expect(await screen.findByText("Artikel „Kerzenhalter alt“ wurde reaktiviert.")).toBeTruthy();
    const [url, init] = requests("PUT", /\/active$/)[0] as [string, RequestInit];
    expect(url).toBe(`/api/articles/${HALTER}/active`);
    expect(JSON.parse(init.body as string)).toEqual({ isActive: true });
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"1"');
  });

  it("on 412 shows the conflict and refreshes the list before the next try", async () => {
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    rows[0]!.etag = '"9"'; // changed elsewhere after the list was loaded
    const before = listGets().length;

    await userEvent.click(actionButton("Stumpenkerze rot deaktivieren"));
    await userEvent.click(
      within(await dialog("Artikel deaktivieren?")).getByRole("button", { name: "Deaktivieren" }),
    );

    expect(await screen.findByText(conflictText)).toBeTruthy();
    await waitFor(() => expect(listGets().length).toBeGreaterThan(before));
    expect(rows[0]!.isActive).toBe(true);
    expect(screen.queryByText("Artikel „Stumpenkerze rot“ wurde deaktiviert.")).toBeNull();
  });

  it("on 404 on delete shows the gone message and refreshes the list", async () => {
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    rows = rows.filter((r) => r.id !== STUMPENKERZE); // deleted elsewhere
    // The row is still on screen, the server answers 404 for it.
    const before = listGets().length;

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(await screen.findByText(goneText)).toBeTruthy();
    await waitFor(() => expect(listGets().length).toBeGreaterThan(before));
    await waitFor(() => expect(screen.queryByRole("row", { name: /Stumpenkerze rot/ })).toBeNull());
  });

  it("on 409 hasStock closes the dialog, names the stock and keeps the row active", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderList();
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "PUT" && /\/active$/.test(url)
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasStock", stockTotal: 2.5 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot deaktivieren"));
    await userEvent.click(
      within(await dialog("Artikel deaktivieren?")).getByRole("button", { name: "Deaktivieren" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ hat noch Bestand (2,5) und kann nicht deaktiviert werden.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("row", { name: /Stumpenkerze rot/ })).toBeTruthy();
    expect(rows[0]!.isActive).toBe(true);
  });

  it("on 409 hasStockMovements closes the dialog, names the count and keeps the row", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasStockMovements", count: 2 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ hat 2 abgeschlossene Lagerbewegungen und kann nicht gelöscht werden. Sie können den Artikel stattdessen deaktivieren.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("row", { name: /Stumpenkerze rot/ })).toBeTruthy();
  });

  it("on 409 hasStockMovements with one movement uses the singular text", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasStockMovements", count: 1 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ hat 1 abgeschlossene Lagerbewegung und kann nicht gelöscht werden. Sie können den Artikel stattdessen deaktivieren.",
      ),
    ).toBeTruthy();
  });

  it("on 409 hasInventoryEntries closes the dialog, names the count and keeps the row", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasInventoryEntries", count: 3 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ wurde in 3 Inventurzählungen erfasst und kann nicht gelöscht werden. Bitte deaktivieren.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("row", { name: /Stumpenkerze rot/ })).toBeTruthy();
  });

  it("on 409 hasInventoryEntries with one count uses the singular text", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasInventoryEntries", count: 1 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ wurde in einer Inventurzählung erfasst und kann nicht gelöscht werden. Bitte deaktivieren.",
      ),
    ).toBeTruthy();
  });

  it("Admin deletes after an irreversible confirmation and the row is gone", async () => {
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    const d = await dialog("Artikel löschen?");
    expect(d.textContent).toContain(
      "„Stumpenkerze rot“ wird endgültig gelöscht. Seine EANs werden frei. Das kann nicht rückgängig gemacht werden.",
    );
    const confirm = within(d).getByRole("button", { name: "Endgültig löschen" });
    expect(confirm.className).toMatch(/danger/i);
    expect(document.activeElement).toBe(cancelIn(d));
    expect(requests("DELETE", /\/api\/articles\//)).toHaveLength(0);

    await userEvent.click(confirm);

    expect(await screen.findByText("Artikel „Stumpenkerze rot“ wurde gelöscht.")).toBeTruthy();
    const [url, init] = requests("DELETE", /\/api\/articles\//)[0] as [string, RequestInit];
    expect(url).toBe(`/api/articles/${STUMPENKERZE}`);
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"1"');
    await waitFor(() => expect(screen.queryByRole("row", { name: /Stumpenkerze rot/ })).toBeNull());
  });

  it("cancelling the delete sends no DELETE and returns focus to the row's delete button", async () => {
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    const button = actionButton("Stumpenkerze rot löschen");

    await userEvent.click(button);
    await userEvent.keyboard("{Escape}");

    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(requests("DELETE", /\/api\/articles\//)).toHaveLength(0);
    await waitFor(() => expect(document.activeElement).toBe(button));
  });

  it("has no axe violations with the row actions and an open confirmation", async () => {
    renderList(admin);
    await screen.findByRole("row", { name: /Stumpenkerze rot/ });
    expect((await axe(document.body)).violations).toEqual([]);

    await userEvent.click(actionButton("Stumpenkerze rot deaktivieren"));
    await dialog("Artikel deaktivieren?");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("Article details: header actions (US4)", () => {
  const path = `${LIST}/${STUMPENKERZE}`;

  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    rows = [row(STUMPENKERZE, "Stumpenkerze rot", true)];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers edit (link), deactivate and Admin delete in the header, named after the article", async () => {
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });

    expect(
      screen.getByRole("link", { name: "Stumpenkerze rot bearbeiten" }).getAttribute("href"),
    ).toBe(`${path}/bearbeiten`);
    expect(actionButton("Stumpenkerze rot deaktivieren")).toBeTruthy();
    expect(actionButton("Stumpenkerze rot löschen")).toBeTruthy();
  });

  it("hides delete from Users and every action from viewers", async () => {
    renderAt(path, editor);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    expect(screen.queryByRole("button", { name: "Stumpenkerze rot löschen" })).toBeNull();
    expect(screen.getByRole("link", { name: "Stumpenkerze rot bearbeiten" })).toBeTruthy();
    cleanup();

    renderAt(path, viewer);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    expect(screen.queryByRole("link", { name: /bearbeiten/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /deaktivieren|löschen/ })).toBeNull();
  });

  it("deactivates after confirmation and shows the badge and the message", async () => {
    renderAt(path, admin);
    await userEvent.click(
      await screen.findByRole("button", { name: "Stumpenkerze rot deaktivieren" }),
    );
    await userEvent.click(
      within(await dialog("Artikel deaktivieren?")).getByRole("button", { name: "Deaktivieren" }),
    );

    expect(await screen.findByText("Artikel „Stumpenkerze rot“ wurde deaktiviert.")).toBeTruthy();
    expect(
      await screen.findByRole("button", { name: "Stumpenkerze rot reaktivieren" }),
    ).toBeTruthy();
    expect(screen.getByRole("heading", { level: 1 }).textContent).toContain(
      t("common.status.inactive"),
    );
  });

  it("returns focus to the header button after Abbrechen", async () => {
    renderAt(path, admin);
    const button = await screen.findByRole("button", { name: "Stumpenkerze rot deaktivieren" });

    await userEvent.click(button);
    await userEvent.click(cancelIn(await dialog("Artikel deaktivieren?")));

    await waitFor(() => expect(document.activeElement).toBe(button));
    expect(requests("PUT", /\/active$/)).toHaveLength(0);
  });

  it("deletes after confirmation and returns to the list with the message", async () => {
    const router = renderAt(path, admin);
    await userEvent.click(await screen.findByRole("button", { name: "Stumpenkerze rot löschen" }));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(await screen.findByText("Artikel „Stumpenkerze rot“ wurde gelöscht.")).toBeTruthy();
    expect(router.state.location.pathname).toBe(LIST);
    expect(requests("DELETE", /\/api\/articles\//)).toHaveLength(1);
  });

  it("on 412 shows the conflict and reads the article again", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    // Another editor renames it and the next PUT is refused.
    rows[0]!.name = "Stumpenkerze grün";
    rows[0]!.etag = '"5"';
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "PUT" && /\/active$/.test(String(url))
        ? Promise.resolve(json(412, { status: 412, traceId: "x" }))
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot deaktivieren"));
    await userEvent.click(
      within(await dialog("Artikel deaktivieren?")).getByRole("button", { name: "Deaktivieren" }),
    );

    expect(await screen.findByText(conflictText)).toBeTruthy();
    expect(
      await screen.findByRole("heading", { level: 1, name: /Stumpenkerze grün/ }),
    ).toBeTruthy();
  });

  it("on 404 on delete goes back to the list with the gone message", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    const router = renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(new Response(null, { status: 404 }))
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(await screen.findByText(goneText)).toBeTruthy();
    await waitFor(() => expect(router.state.location.pathname).toBe(LIST));
  });

  it("on 409 hasStock stays on the details page with the refusal message", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "PUT" && /\/active$/.test(url)
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasStock", stockTotal: 12 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot deaktivieren"));
    await userEvent.click(
      within(await dialog("Artikel deaktivieren?")).getByRole("button", { name: "Deaktivieren" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ hat noch Bestand (12) und kann nicht deaktiviert werden.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("heading", { level: 1, name: /Stumpenkerze rot/ })).toBeTruthy();
    expect(actionButton("Stumpenkerze rot deaktivieren")).toBeTruthy();
  });

  it("on 409 hasStockMovements stays on the details page with the refusal message", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasStockMovements", count: 2 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ hat 2 abgeschlossene Lagerbewegungen und kann nicht gelöscht werden. Sie können den Artikel stattdessen deaktivieren.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("heading", { level: 1, name: /Stumpenkerze rot/ })).toBeTruthy();
  });

  it("on 409 hasInventoryEntries stays on the details page with the refusal message", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      method(init) === "DELETE"
        ? Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "hasInventoryEntries", count: 2 }),
          )
        : defaultImpl(url, init),
    );

    await userEvent.click(actionButton("Stumpenkerze rot löschen"));
    await userEvent.click(
      within(await dialog("Artikel löschen?")).getByRole("button", { name: "Endgültig löschen" }),
    );

    expect(
      await screen.findByText(
        "„Stumpenkerze rot“ wurde in 2 Inventurzählungen erfasst und kann nicht gelöscht werden. Bitte deaktivieren.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.getByRole("heading", { level: 1, name: /Stumpenkerze rot/ })).toBeTruthy();
  });

  it("has no axe violations on the details page with its actions", async () => {
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    await screen.findByRole("heading", { level: 2, name: t("common.history.title") });
    await userEvent.click(screen.getByRole("button", { name: t("common.history.title") }));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
