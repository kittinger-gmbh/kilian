import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt, text } from "../../detailsTestUtils";

// Contract (ui-routes.md "Admin: Konten (formerly Erlöskonten)"; research R2):
//   - /admin/konten lists asset (2000 to 2999) and proceeds accounts (4000 to 4999) by number; column "Typ"
//     ("Aktivkonto" / "Erlöskonto"); segmented filter "Alle" | "Aktivkonten" | "Erlöskonten".
//   - The add dialog shows the type as soon as four digits are typed; "Steuersatz" only for 4xxx.
//   - Out of range: "Die Kontonummer muss zwischen 2000 und 2999 (Aktivkonto) oder 4000 und 4999 (Erlöskonto) liegen."
//   - /admin/erloeskonten redirects (replace) to /admin/konten.

const taxRates = [
  { id: "tr1", percentage: 20, isActive: true, proceedsAccountCount: 1, etag: '"1"' },
];
const accounts = [
  {
    id: "a1",
    accountNumber: 2700,
    name: "Kasse",
    kind: "asset",
    taxRate: null,
    isActive: true,
    categoryCount: 0,
    etag: '"1"',
  },
  {
    id: "p1",
    accountNumber: 4020,
    name: "Erlöse 20 %",
    kind: "proceeds",
    taxRate: { id: "tr1", percentage: 20, isActive: true },
    isActive: true,
    categoryCount: 2,
    etag: '"2"',
  },
];

const fetchMock = vi.fn();

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/proceeds-accounts" && method === "GET")
      return Promise.resolve(json(200, accounts));
    if (url === "/api/tax-rates") return Promise.resolve(json(200, taxRates));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const rows = () => screen.getAllByRole("row").slice(1);

async function openAddDialog() {
  await userEvent.click(await screen.findByRole("button", { name: /hinzufügen/ }));
  return screen.findByRole("dialog");
}

describe("Konten (formerly Erlöskonten)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("is titled Konten and shows the type of every account in a Typ column", async () => {
    serve();
    renderAt("/admin/konten");

    expect(
      await screen.findByRole("heading", { level: 1, name: t("accounts.title") }),
    ).toBeTruthy();
    expect(screen.getByRole("columnheader", { name: t("accounts.col.type") })).toBeTruthy();
    expect(text(rows()[0]!)).toContain(t("accounts.type.asset"));
    expect(text(rows()[1]!)).toContain(t("accounts.type.proceeds"));
  });

  it("filters by type with the segmented control Alle / Aktivkonten / Verrechnungskonten / Erlöskonten", async () => {
    serve();
    renderAt("/admin/konten");
    await screen.findByRole("heading", { level: 1, name: t("accounts.title") });
    const group = screen.getByRole("radiogroup");

    expect(within(group).getAllByRole("radio").map(text)).toEqual([
      t("accounts.filter.all"),
      t("accounts.filter.asset"),
      t("accounts.filter.clearing"),
      t("accounts.filter.proceeds"),
    ]);
    await userEvent.click(within(group).getByRole("radio", { name: t("accounts.filter.asset") }));
    expect(rows()).toHaveLength(1);
    expect(text(rows()[0]!)).toContain("2700");
  });

  it("shows the type after four digits and asks for a tax rate only for 4xxx numbers", async () => {
    serve();
    renderAt("/admin/konten");
    const dialog = await openAddDialog();
    const number = within(dialog).getByRole("textbox", { name: t("proceedsAccounts.form.number") });

    await userEvent.type(number, "2700");
    expect(within(dialog).getByText(t("accounts.type.asset"))).toBeTruthy();
    expect(
      within(dialog).queryByRole("combobox", {
        name: new RegExp(`^${t("accounts.form.taxRate")}`),
      }),
    ).toBeNull();

    await userEvent.clear(number);
    await userEvent.type(number, "4020");
    expect(within(dialog).getByText(t("accounts.type.proceeds"))).toBeTruthy();
    expect(
      within(dialog).getByRole("combobox", { name: new RegExp(`^${t("accounts.form.taxRate")}`) }),
    ).toBeTruthy();
  });

  it("shows the range message for a number outside both ranges", async () => {
    serve();
    renderAt("/admin/konten");
    const dialog = await openAddDialog();

    await userEvent.type(
      within(dialog).getByRole("textbox", { name: t("proceedsAccounts.form.number") }),
      "1999",
    );

    expect(within(dialog).getByText(t("accounts.range"))).toBeTruthy();
  });

  it("redirects the former Erlöskonten route to Konten", async () => {
    serve();
    const router = renderAt("/admin/erloeskonten");

    expect(
      await screen.findByRole("heading", { level: 1, name: t("accounts.title") }),
    ).toBeTruthy();
    expect(router.state.location.pathname).toBe("/admin/konten");
  });
});
