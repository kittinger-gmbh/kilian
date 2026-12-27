import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";

// Feature 017 (ui-routes.md "Konten"; FR-037, FR-038): accounts 3000 to 3999 are Verrechnungskonten without a tax rate.

const taxRates = [
  { id: "tr1", percentage: 20, isActive: true, proceedsAccountCount: 1, etag: '"1"' },
];
const clearing = {
  id: "c1",
  accountNumber: 3600,
  name: "Verrechnung Karten",
  kind: "clearing",
  taxRate: null,
  isActive: true,
  categoryCount: 0,
  etag: '"1"',
};
const proceeds = {
  id: "p1",
  accountNumber: 4020,
  name: "Erlöse 20 %",
  kind: "proceeds",
  taxRate: { id: "tr1", percentage: 20, isActive: true },
  isActive: true,
  categoryCount: 2,
  etag: '"2"',
};
const details = (account: object) => ({
  ...account,
  categories: [],
  created: { at: "2026-03-01T10:00:00Z", by: "Erika" },
  lastChanged: { at: "2026-03-01T10:00:00Z", by: "Erika" },
});

const fetchMock = vi.fn();

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/proceeds-accounts" && method === "GET")
      return Promise.resolve(json(200, [clearing, proceeds]));
    if (url === "/api/proceeds-accounts" && method === "POST")
      return Promise.resolve(json(201, clearing, { ETag: '"1"' }));
    if (url === "/api/proceeds-accounts/c1")
      return Promise.resolve(json(200, details(clearing), { ETag: '"1"' }));
    if (url === "/api/proceeds-accounts/c1/history") return Promise.resolve(json(200, []));
    if (url === "/api/tax-rates") return Promise.resolve(json(200, taxRates));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const rows = () => screen.getAllByRole("row").slice(1);
const rateName = new RegExp(`^${t("accounts.form.taxRate")}`);

describe("Verrechnungskonto", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("is named as the type in the list and filtered with Verrechnungskonten", async () => {
    renderAt("/admin/konten");
    await screen.findByRole("table");
    expect(text(rows()[0]!)).toContain("Verrechnungskonto");

    const group = screen.getByRole("radiogroup");
    expect(within(group).getAllByRole("radio").map(text)).toEqual([
      "Alle",
      "Aktivkonten",
      "Verrechnungskonten",
      "Erlöskonten",
    ]);
    await userEvent.click(within(group).getByRole("radio", { name: "Verrechnungskonten" }));
    expect(rows()).toHaveLength(1);
    expect(text(rows()[0]!)).toContain("3600");
  });

  it("shows the three ranges, the type and no tax rate field for a 3xxx number", async () => {
    renderAt("/admin/konten");
    await userEvent.click(await screen.findByRole("button", { name: t("proceedsAccounts.add") }));
    const dialog = await screen.findByRole("dialog");
    expect(
      within(dialog).getByText(
        "2000–2999 Aktivkonto, 3000–3999 Verrechnungskonto (nur Kommissionsware), 4000–4999 Erlöskonto",
      ),
    ).toBeTruthy();

    await userEvent.type(
      within(dialog).getByRole("textbox", { name: t("proceedsAccounts.form.number") }),
      "3600",
    );
    expect(within(dialog).getByText("Verrechnungskonto")).toBeTruthy();
    expect(within(dialog).queryByRole("combobox", { name: rateName })).toBeNull();

    await userEvent.type(
      within(dialog).getByRole("textbox", { name: t("proceedsAccounts.form.name") }),
      "Verrechnung Karten",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("proceedsAccounts.form.save") }),
    );
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const post = fetchMock.mock.calls.find(([, init]) => (init as RequestInit)?.method === "POST")!;
    expect(JSON.parse((post[1] as RequestInit).body as string)).toEqual({
      accountNumber: 3600,
      name: "Verrechnung Karten",
    });
  });

  it("has no tax rate row on the details page and none in the edit dialog", async () => {
    renderAt("/admin/konten/c1");
    await screen.findByRole("heading", { level: 1, name: "3600 – Verrechnung Karten" });
    expect(screen.getByText("Verrechnungskonto")).toBeTruthy();
    expect(screen.queryByText(t("proceedsAccounts.column.taxRate"))).toBeNull();

    await userEvent.click(
      screen.getByRole("button", {
        name: t("proceedsAccounts.action.edit.label", { name: "3600 – Verrechnung Karten" }),
      }),
    );
    const dialog = await screen.findByRole("dialog");
    await within(dialog).findByRole("textbox", { name: t("proceedsAccounts.form.name") });
    expect(within(dialog).queryByText(t("proceedsAccounts.form.taxRate"))).toBeNull();
  });
});
