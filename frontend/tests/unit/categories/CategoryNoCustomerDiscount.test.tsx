import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { json, renderAt, text } from "../detailsTestUtils";
import { chooseOption } from "../selectHelpers";
import { setViewport } from "../shellTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Categories (amended 003 dialog)"):
//   - CategoryFormDialog (Admins): checkbox "Kein Kundenrabatt" with the hint "Gilt auch für alle Unterkategorien.";
//     the value is sent as noCustomerDiscount on create and on save.
//   - A subcategory whose parent excludes customer discounts shows "Kein Kundenrabatt (von {Oberkategorie})".

const fetchMock = vi.fn();
const accounts = [
  { id: "p1", accountNumber: 4020, kind: "proceeds", name: "Erlöse 20 %", isActive: true },
];
const account = { id: "p1", accountNumber: 4020, name: "Erlöse 20 %", isActive: true };

const top = {
  id: "c1",
  name: "Getränke",
  displayName: "Getränke",
  parentId: null,
  proceedsAccount: account,
  isActive: true,
  isLeaf: false,
  subcategoryCount: 1,
  activeArticleCount: 0,
  noCustomerDiscount: false,
  etag: '"2"',
  created: { at: "2026-03-01T09:00:00Z", by: "Erika Muster" },
  lastChanged: { at: "2026-03-01T09:00:00Z", by: "Erika Muster" },
  parent: null,
  subcategories: [{ id: "s1", displayName: "Getränke | Wein", isActive: true }],
};

const sub = {
  ...top,
  id: "s1",
  name: "Wein",
  displayName: "Getränke | Wein",
  parentId: "c1",
  isLeaf: true,
  subcategoryCount: 0,
  subcategories: [],
  parent: { id: "c1", displayName: "Getränke", isActive: true },
};

function serve(options: { parentExcluded?: boolean; put?: () => Response } = {}) {
  // The parent's own flag is read from its details (the parent reference of a subcategory does not carry it).
  const parent = { ...top, noCustomerDiscount: options.parentExcluded ?? false };
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/categories" && method === "GET") return Promise.resolve(json(200, [top]));
    if (url === "/api/categories" && method === "POST")
      return Promise.resolve(json(201, { ...top, id: "c9", name: "Bier" }));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, accounts));
    if (url === "/api/categories/c1" && method === "GET")
      return Promise.resolve(json(200, parent, { ETag: '"2"' }));
    if (url === "/api/categories/c1" && method === "PUT")
      return Promise.resolve(options.put?.() ?? json(200, top));
    if (url === "/api/categories/s1" && method === "GET")
      return Promise.resolve(json(200, sub, { ETag: '"3"' }));
    if (url === "/api/categories/c1/history" || url === "/api/categories/s1/history")
      return Promise.resolve(json(200, []));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  return parent;
}

const bodyOf = (method: string, path: string) => {
  const call = fetchMock.mock.calls.find(
    ([url, init]) => String(url) === path && (init?.method ?? "GET") === method,
  );
  return call ? JSON.parse(String(call[1]?.body)) : undefined;
};

describe("Category: Kein Kundenrabatt (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers the checkbox with its hint in the add dialog and sends the value", async () => {
    serve();
    renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("button", { name: "Kategorie hinzufügen" }));
    const dialog = await screen.findByRole("dialog");

    const checkbox = within(dialog).getByRole("checkbox", { name: "Kein Kundenrabatt" });
    expect(within(dialog).getByText("Gilt auch für alle Unterkategorien.")).toBeTruthy();
    expect((checkbox as HTMLInputElement).checked).toBe(false);

    await userEvent.click(checkbox);
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Bier");
    await chooseOption(
      within(dialog).getByRole("combobox", { name: /^Erlöskonto/ }),
      "4020 – Erlöse 20 %",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(bodyOf("POST", "/api/categories")).toBeDefined());
    expect(bodyOf("POST", "/api/categories")).toMatchObject({
      name: "Bier",
      proceedsAccountId: "p1",
      noCustomerDiscount: true,
    });
  });

  it("shows the checkbox in the edit dialog with the stored value and saves a change", async () => {
    serve();
    renderAt("/admin/kategorien/c1");
    await userEvent.click(
      await screen.findByRole("button", { name: "Kategorie Getränke bearbeiten" }),
    );
    const dialog = await screen.findByRole("dialog");
    const checkbox = await within(dialog).findByRole("checkbox", { name: "Kein Kundenrabatt" });
    expect((checkbox as HTMLInputElement).checked).toBe(false);

    await userEvent.click(checkbox);
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(bodyOf("PUT", "/api/categories/c1")).toBeDefined());
    expect(bodyOf("PUT", "/api/categories/c1")).toMatchObject({ noCustomerDiscount: true });
  });

  it("shows the inherited note on a subcategory whose parent excludes customer discounts", async () => {
    serve({ parentExcluded: true });
    renderAt("/admin/kategorien/s1");

    expect(await screen.findByText("Kein Kundenrabatt (von Getränke)")).toBeTruthy();
  });

  it("has no accessibility violations with the add dialog open", async () => {
    serve();
    renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("button", { name: "Kategorie hinzufügen" }));
    const dialog = await screen.findByRole("dialog");
    await screen.findByRole("checkbox", { name: "Kein Kundenrabatt" });

    expect((await axe(dialog)).violations).toEqual([]);
    expect(text(dialog)).toContain("Kein Kundenrabatt");
  });
});
