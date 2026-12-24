import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { chooseMatching, chooseOption, optionTextsOf } from "../../selectHelpers";
import { json, renderAt, text } from "../../detailsTestUtils";

// Contract: ui-routes.md "Admin: register form": the optional field "Kartenterminal" lists the active terminals with
// their status in the option text, first option "Kein Kartenterminal"; the details page shows the terminal or
// "Kein Kartenterminal".

const locations = [{ id: "l1", name: "Laden", isActive: true }];
const accounts = [
  {
    id: "a1",
    accountNumber: 2700,
    name: "Kasse 2700",
    kind: "asset",
    isActive: true,
    taxRate: null,
  },
];
const terminals = [
  { id: "t1", name: "Solo Theke", status: "online", isActive: true },
  { id: "t2", name: "Solo Alt", status: "lockInactive", isActive: true },
  // An unavailable or unknown menu lock keeps the status `online` and warns nowhere.
  { id: "t3", name: "Solo Neu", status: "online", isActive: true },
];
const register = {
  id: "r1",
  name: "Kasse Eingang",
  location: { id: "l1", name: "Laden", isActive: true },
  account: { id: "a1", accountNumber: 2700, name: "Kasse 2700", kind: "asset", isActive: true },
  isActive: true,
  balance: 0,
  dayStatus: "none",
  hasTransactions: false,
  cardTerminal: { id: "t1", name: "Solo Theke", status: "online" },
  etag: '"1"',
  created: { at: "2026-11-01T09:00:00Z", by: "Erika Muster" },
  lastChanged: { at: "2026-11-01T09:00:00Z", by: "Erika Muster" },
};

const fetchMock = vi.fn();

const posts = () =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url) === "/api/registers" && init?.method === "POST",
  );

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/stock-locations") return Promise.resolve(json(200, locations));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, accounts));
    if (url === "/api/card-terminals" && method === "GET")
      return Promise.resolve(json(200, terminals));
    if (url === "/api/registers" && method === "GET") return Promise.resolve(json(200, []));
    if (url === "/api/registers" && method === "POST")
      return Promise.resolve(json(201, { ...register, id: "r2" }, { ETag: '"2"' }));
    if (url === "/api/registers/r1" && method === "GET")
      return Promise.resolve(json(200, register, { ETag: '"1"' }));
    if (url === "/api/registers/r1/history") return Promise.resolve(json(200, []));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

async function openAddDialog() {
  await userEvent.click(await screen.findByRole("button", { name: t("registers.add") }));
  return screen.findByRole("dialog");
}

const terminalField = () =>
  screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.cardTerminal")}`) });

describe("Kartenterminal field of the register form (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers no terminal first and then the active terminals with their status", async () => {
    renderAt("/admin/kassen");
    await openAddDialog();

    expect(await optionTextsOf(terminalField())).toEqual([
      t("registers.form.noCardTerminal"),
      "Solo Theke (Online)",
      "Solo Alt (Menüsperre nicht aktiv)",
      "Solo Neu (Online)",
    ]);
  });

  it("sends the chosen terminal with the register", async () => {
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();

    await userEvent.type(
      screen.getByRole("textbox", { name: t("registers.form.name") }),
      "Kasse Neu",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.location")}`) }),
      "Laden",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.account")}`) }),
      "2700 – Kasse 2700",
    );
    await chooseOption(terminalField(), "Solo Theke (Online)");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(posts()).toHaveLength(1));
    const body = JSON.parse((posts()[0]![1] as RequestInit).body as string);
    expect(body).toEqual({
      name: "Kasse Neu",
      locationId: "l1",
      accountId: "a1",
      cardTerminalId: "t1",
      receiptPrinterId: null,
    });
  });

  it("sends no terminal when 'Kein Kartenterminal' stays chosen", async () => {
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();

    await userEvent.type(
      screen.getByRole("textbox", { name: t("registers.form.name") }),
      "Kasse Neu",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.location")}`) }),
      "Laden",
    );
    await chooseMatching(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.account")}`) }),
      /2700/,
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(posts()).toHaveLength(1));
    const body = JSON.parse((posts()[0]![1] as RequestInit).body as string);
    expect(body.cardTerminalId).toBeNull();
  });

  it("shows the assigned terminal on the details page", async () => {
    renderAt("/admin/kassen/r1");

    const facts = await screen.findByText(t("registers.fact.cardTerminal"));
    expect(text(facts.parentElement as HTMLElement)).toContain("Solo Theke (Online)");
  });
});
