import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { json, plainUser, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Discount levels"):
//   - /admin/rabattstufen: h1 "Rabattstufen"; table Name, Rabatt "{p} %", Kunden (count); the default level carries the
//     "Standard" badge; button "Rabattstufe hinzufügen" opens the dialog "Neue Rabattstufe" (Name, Rabatt in %).
//   - Validation messages are shown per field; a duplicate name comes back from the server as a field error.
//   - Users without discountLevels.manage get the forbidden page and no request.

const fetchMock = vi.fn();

const levels = [
  {
    id: "l1",
    name: "Gold",
    percent: 10,
    isDefault: true,
    customerCount: 3,
    created: { at: "2026-03-01T09:00:00Z", by: "Erika Muster" },
    changed: { at: "2026-03-04T14:05:00Z", by: "Max Beispiel" },
  },
  {
    id: "l2",
    name: "Silber",
    percent: 5,
    isDefault: false,
    customerCount: 0,
    created: { at: "2026-03-02T09:00:00Z", by: "Erika Muster" },
    changed: { at: "2026-03-02T09:00:00Z", by: "Erika Muster" },
  },
];

/** Serves the list and the create request; `create` overrides the POST answer. */
function serve(create?: () => Response) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/discount-levels" && method === "GET")
      return Promise.resolve(json(200, levels));
    if (url === "/api/discount-levels" && method === "POST")
      return Promise.resolve(
        create?.() ?? json(201, { ...levels[1], id: "l3", name: "Bronze", percent: 7.5 }),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const levelCalls = (method: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url) === "/api/discount-levels" && (init?.method ?? "GET") === method,
  );

async function openAddDialog() {
  await userEvent.click(await screen.findByRole("button", { name: "Rabattstufe hinzufügen" }));
  return screen.findByRole("dialog", { name: "Neue Rabattstufe" });
}

describe("Discount level list (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists the levels with percent, the Standard badge and the customer count", async () => {
    serve();
    renderAt("/admin/rabattstufen");

    expect(await screen.findByRole("heading", { level: 1, name: "Rabattstufen" })).toBeTruthy();
    const rows = (await screen.findAllByRole("row")).slice(1);
    expect(rows.map((row) => Array.from(row.querySelectorAll("th, td"), text))).toEqual([
      ["GoldStandard", "10 %", "3"],
      ["Silber", "5 %", "0"],
    ]);
    expect(screen.getByRole("link", { name: "Gold" }).getAttribute("href")).toBe(
      "/admin/rabattstufen/l1",
    );
  });

  it("shows the field messages for an empty name and an empty percent", async () => {
    serve();
    renderAt("/admin/rabattstufen");
    const dialog = await openAddDialog();

    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(await within(dialog).findByText("Bitte geben Sie einen Namen ein.")).toBeTruthy();
    expect(within(dialog).getByText("Bitte geben Sie einen Rabatt ein.")).toBeTruthy();
    expect(levelCalls("POST")).toHaveLength(0);
  });

  it("rejects a percent above 100 and one with more than two decimals", async () => {
    serve();
    renderAt("/admin/rabattstufen");
    const dialog = await openAddDialog();
    const percent = within(dialog).getByRole("textbox", { name: "Rabatt in %" });

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Zu hoch");
    await userEvent.type(percent, "150");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));
    expect(
      await within(dialog).findByText("Der Rabatt muss zwischen 0 und 100 % liegen."),
    ).toBeTruthy();

    await userEvent.clear(percent);
    await userEvent.type(percent, "1,234");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));
    expect(
      await within(dialog).findByText("Der Rabatt darf höchstens zwei Nachkommastellen haben."),
    ).toBeTruthy();
    expect(levelCalls("POST")).toHaveLength(0);
  });

  it("creates a level with the decimal comma parsed and announces it", async () => {
    serve();
    renderAt("/admin/rabattstufen");
    const dialog = await openAddDialog();

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Bronze");
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Rabatt in %" }), "7,5");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(levelCalls("POST")).toHaveLength(1));
    const [, init] = levelCalls("POST")[0]!;
    expect(JSON.parse(String(init?.body))).toEqual({ name: "Bronze", percent: 7.5 });
    expect(await screen.findByText("Rabattstufe „Bronze“ wurde angelegt.")).toBeTruthy();
    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: "Neue Rabattstufe" })).toBeNull(),
    );
  });

  it("shows the duplicate-name message from the server next to the name", async () => {
    serve(() => json(400, { errors: { name: ["duplicate"] } }));
    renderAt("/admin/rabattstufen");
    const dialog = await openAddDialog();

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "Gold");
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Rabatt in %" }), "10");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(
      await within(dialog).findByText("Es gibt bereits eine Rabattstufe mit diesem Namen."),
    ).toBeTruthy();
  });

  it("has no accessibility violations with the dialog open", async () => {
    serve();
    renderAt("/admin/rabattstufen");
    const dialog = await openAddDialog();

    expect((await axe(dialog)).violations).toEqual([]);
  });

  it("gives users without discountLevels.manage the forbidden page and no request", async () => {
    serve();
    renderAt("/admin/rabattstufen", plainUser);

    await waitFor(() => expect(screen.queryByRole("heading", { name: "Rabattstufen" })).toBeNull());
    expect(
      fetchMock.mock.calls.some(([url]) => String(url).startsWith("/api/discount-levels")),
    ).toBe(false);
  });
});
