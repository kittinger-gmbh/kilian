import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt, text } from "../../detailsTestUtils";

// Contract (specs/010-pos-checkout/contracts/ui-routes.md "Admin: Kassen", data-model "Registers"):
//   - /admin/kassen lists every register (active and deactivated) by name: table with Name, Lagerort, Konto,
//     Kassastand (the status is an inline badge next to the name, section 3); toolbar with a search field and the
//     toggle "Deaktivierte anzeigen" (off by default:
//     deactivated registers are hidden until it is on); the add button "Kasse anlegen".
//   - GET /api/registers (registers.view) returns RegisterDetails-like rows with balance and dayStatus.
//   - The list is section 3 of the design guidelines: a table on desktop, the empty and no-result texts.

const registers = [
  {
    id: "r1",
    name: "Kasse Eingang",
    location: { id: "l1", name: "Laden" },
    account: { id: "a1", accountNumber: 2700, name: "Kasse 2700", kind: "asset", isActive: true },
    isActive: true,
    balance: 125.5,
    dayStatus: "open",
    openDayDate: "2026-11-14",
    openedAt: "2026-11-14T08:01:00+01:00",
    etag: '"1"',
  },
  {
    id: "r2",
    name: "Kasse Hinten",
    location: { id: "l2", name: "Lager" },
    account: { id: "a2", accountNumber: 2710, name: "Kasse 2710", kind: "asset", isActive: true },
    isActive: true,
    balance: 0,
    dayStatus: "none",
    openDayDate: null,
    openedAt: null,
    etag: '"2"',
  },
  {
    id: "r3",
    name: "Kasse Alt",
    location: { id: "l1", name: "Laden" },
    account: { id: "a1", accountNumber: 2700, name: "Kasse 2700", kind: "asset", isActive: true },
    isActive: false,
    balance: 0,
    dayStatus: "none",
    openDayDate: null,
    openedAt: null,
    etag: '"3"',
  },
];

const fetchMock = vi.fn();

function serve(list: unknown[] = registers) {
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = new URL(String(input), "http://localhost").pathname;
    if (url === "/api/registers") return Promise.resolve(json(200, list));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const rows = () => screen.getAllByRole("row").slice(1);

describe("Kassen list (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the active registers with location, account and balance, without a status badge", async () => {
    serve();
    renderAt("/admin/kassen");

    expect(
      await screen.findByRole("heading", { level: 1, name: t("registers.title") }),
    ).toBeTruthy();
    const active = await screen.findByText("Kasse Eingang");
    const row = active.closest("tr")!;
    expect(text(row)).toContain("Laden");
    expect(text(row)).toContain("Kasse 2700");
    expect(text(row)).toContain("125,50 €");
    expect(text(row)).not.toContain(t("registers.status.inactive"));
    expect(screen.queryByText("Kasse Alt")).toBeNull();
    expect(rows()).toHaveLength(2);
  });

  it('shows the deactivated registers after switching on "Deaktivierte anzeigen"', async () => {
    serve();
    renderAt("/admin/kassen");
    await screen.findByText("Kasse Eingang");

    await userEvent.click(screen.getByRole("switch", { name: t("common.showInactive") }));

    const inactive = await screen.findByText("Kasse Alt");
    const row = inactive.closest("tr")!;
    expect(within(row).getByRole("rowheader").textContent).toContain(
      t("registers.status.inactive"),
    );
    expect(row.querySelectorAll("td").length).toBe(4);
    expect(rows()).toHaveLength(3);
  });

  it("confirms a row action in an alertdialog before any request is sent", async () => {
    serve();
    renderAt("/admin/kassen");
    await screen.findByText("Kasse Eingang");

    await userEvent.click(
      screen.getByRole("button", {
        name: t("registers.action.delete.label", { name: "Kasse Eingang" }),
      }),
    );

    const dialog = await screen.findByRole("alertdialog");
    expect(within(dialog).getByRole("heading", { name: /Kasse Eingang löschen\?/ })).toBeTruthy();
    expect(
      fetchMock.mock.calls.some(
        ([, init]) => (init as RequestInit | undefined)?.method === "DELETE",
      ),
    ).toBe(false);
  });

  it("filters by name with the search field", async () => {
    serve();
    renderAt("/admin/kassen");
    await screen.findByText("Kasse Eingang");

    await userEvent.type(screen.getByRole("searchbox", { name: /Kasse suchen/ }), "hinten");

    await waitFor(() => expect(rows()).toHaveLength(1));
    expect(screen.getByText("Kasse Hinten")).toBeTruthy();
  });

  it("shows the empty text when there are no registers at all", async () => {
    serve([]);
    renderAt("/admin/kassen");

    expect(await screen.findByText(/Es gibt noch keine Kassen/)).toBeTruthy();
    expect(screen.getByRole("button", { name: t("registers.add") })).toBeTruthy();
  });

  it("has no axe violations on desktop and on a phone", async () => {
    serve();
    renderAt("/admin/kassen");
    await screen.findByText("Kasse Eingang");
    expect((await axe(document.body)).violations).toEqual([]);

    setViewport(true);
    expect((await axe(document.body)).violations).toEqual([]);
    expect(within(document.body).getByText("Kasse Eingang")).toBeTruthy();
  });
});
