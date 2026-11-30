import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt, text } from "../../detailsTestUtils";

// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Admin: terminal list", "Admin: add dialog".
//   - /admin/kartenterminals (cardTerminals.manage): Name (link), Status (text and badge), Menüsperre, Kassen; search,
//     "Deaktivierte anzeigen", "Kartenterminal hinzufügen"; the admin index tile "Kartenterminals" with "{n} aktiv".

const theke = {
  id: "t1",
  name: "Solo Theke",
  status: "online",
  isActive: true,
  menuLock: { active: true, error: null },
  registers: [
    { id: "r1", name: "Kassa 1" },
    { id: "r2", name: "Kassa 2" },
  ],
  etag: '"1"',
};
const alt = {
  id: "t2",
  name: "Solo Alt",
  status: "lockInactive",
  isActive: true,
  menuLock: { active: false, error: "unsupportedFirmware" },
  registers: [],
  etag: '"2"',
};
const ausgemustert = {
  id: "t3",
  name: "Solo Ausgemustert",
  status: "inactive",
  isActive: false,
  menuLock: { active: true, error: null },
  registers: [],
  etag: '"3"',
};

const fetchMock = vi.fn();
let terminals: unknown[] = [];

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = new URL(String(input), "http://localhost");
    if (url.pathname === "/api/card-terminals") return Promise.resolve(json(200, terminals));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const rowOf = async (name: string) =>
  (await screen.findByRole("link", { name })).closest("tr") as HTMLElement;

describe("Kartenterminals list (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    terminals = [theke, alt, ausgemustert];
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists name, status text, Menüsperre and Kassen of each active terminal", async () => {
    renderAt("/admin/kartenterminals");

    const online = await rowOf("Solo Theke");
    expect(text(online)).toContain("Online");
    expect(text(online)).toContain("Aktiv");
    expect(text(online)).toContain("Kassa 1, Kassa 2");

    const lockOff = await rowOf("Solo Alt");
    expect(text(lockOff)).toContain("Menüsperre nicht aktiv");
    expect(text(lockOff)).toContain("Nicht aktiv");
    expect(text(lockOff)).toContain("–");
  });

  it("shows 'Nicht unterstützt' in the Menüsperre column for a device that cannot have a menu lock", async () => {
    terminals = [
      {
        ...alt,
        id: "t4",
        name: "Virtual Solo",
        status: "online",
        menuLock: { active: false, error: "unsupportedModel" },
      },
    ];
    renderAt("/admin/kartenterminals");

    const row = await rowOf("Virtual Solo");
    expect(text(row)).toContain("Online");
    expect(text(row)).toContain("Nicht unterstützt");
  });

  it("hides deactivated terminals until 'Deaktivierte anzeigen' is switched on", async () => {
    renderAt("/admin/kartenterminals");
    await rowOf("Solo Theke");
    expect(screen.queryByRole("link", { name: "Solo Ausgemustert" })).toBeNull();

    await userEvent.click(screen.getByRole("switch", { name: /Deaktivierte anzeigen/ }));

    const inactive = await rowOf("Solo Ausgemustert");
    expect(text(inactive)).toContain(t("cardTerminals.status.inactive"));
  });

  it("shows the empty state when no terminal is paired", async () => {
    terminals = [];
    serve();
    renderAt("/admin/kartenterminals");

    expect(await screen.findByText(t("cardTerminals.empty"))).toBeTruthy();
  });

  it("counts the active terminals on the admin index tile", async () => {
    renderAt("/admin");

    const tile = (await screen.findByText("2 aktiv")).closest("a");
    expect(tile?.textContent).toContain("Kartenterminals");
  });

  it("opens the add dialog from the toolbar", async () => {
    renderAt("/admin/kartenterminals");
    await rowOf("Solo Theke");

    await userEvent.click(screen.getByRole("button", { name: t("cardTerminals.add") }));

    const dialog = await screen.findByRole("dialog");
    expect(
      within(dialog).getByRole("textbox", { name: t("cardTerminals.field.name") }),
    ).toBeTruthy();
  });

  it("has no accessibility violations", async () => {
    renderAt("/admin/kartenterminals");
    await rowOf("Solo Theke");

    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});
