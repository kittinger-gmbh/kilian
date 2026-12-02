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
  menuLock: { active: true, state: "active", error: null },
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
  menuLock: { active: false, state: "inactive", error: null },
  registers: [],
  etag: '"2"',
};
const nichtVerfuegbar = {
  id: "t4",
  name: "Solo Neu",
  status: "online",
  isActive: true,
  menuLock: { active: false, state: "unavailable", error: null },
  registers: [],
  etag: '"4"',
};
const unbekannt = {
  id: "t5",
  name: "Solo Unklar",
  status: "online",
  isActive: true,
  menuLock: { active: false, state: "unknown", error: "readerOffline" },
  registers: [],
  etag: '"5"',
};
const ausgemustert = {
  id: "t3",
  name: "Solo Ausgemustert",
  status: "inactive",
  isActive: false,
  menuLock: { active: true, state: "active", error: null },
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

  it("shows the Menüsperre column per state without any hint", async () => {
    terminals = [theke, alt, nichtVerfuegbar, unbekannt];
    serve();
    renderAt("/admin/kartenterminals");

    const lockCell = async (name: string) =>
      (await rowOf(name)).querySelector('td[data-label="Menüsperre"]') as HTMLElement;
    expect(text(await lockCell("Solo Theke"))).toBe("Aktiv");
    expect(text(await lockCell("Solo Alt"))).toContain("Nicht aktiv");
    expect((await lockCell("Solo Alt")).querySelector("svg")).not.toBeNull();
    expect(text(await lockCell("Solo Neu"))).toBe("Nicht verfügbar");
    expect((await lockCell("Solo Neu")).querySelector("svg")).toBeNull();
    expect(text(await lockCell("Solo Unklar"))).toBe("Unterstützung unbekannt");
    expect((await lockCell("Solo Unklar")).querySelector("svg")).toBeNull();
    // Online status for an unavailable or unknown lock, and no list hint about firmware.
    expect(text(await rowOf("Solo Neu"))).toContain("Online");
    expect(text(await rowOf("Solo Unklar"))).toContain("Online");
    expect(document.body.textContent).not.toMatch(/Firmware|Aktualisierung/);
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
