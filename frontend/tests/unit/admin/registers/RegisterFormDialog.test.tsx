import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { chooseOption, optionTextsOf } from "../../selectHelpers";
import { json, renderAt } from "../../detailsTestUtils";

// Contract (ui-routes.md "Admin: Kassen"): the form dialog offers only active locations and only active asset
// accounts (2000 to 2999); the account is disabled with the hint "Nach der ersten Buchung nicht mehr änderbar."
// once the register has a transaction. Server refusals: 409 nameTaken on the name field.

const locations = [
  { id: "l1", name: "Laden", isActive: true },
  { id: "l2", name: "Lager", isActive: true },
  { id: "l3", name: "Alt", isActive: false },
];
const accounts = [
  {
    id: "a1",
    accountNumber: 2700,
    name: "Kasse 2700",
    kind: "asset",
    isActive: true,
    taxRate: null,
  },
  {
    id: "a2",
    accountNumber: 2710,
    name: "Kasse 2710",
    kind: "asset",
    isActive: false,
    taxRate: null,
  },
  {
    id: "p1",
    accountNumber: 4020,
    name: "Erlöse 20 %",
    kind: "proceeds",
    isActive: true,
    taxRate: { percentage: 20 },
  },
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
  etag: '"1"',
};

const fetchMock = vi.fn();

const calls = (method: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      String(url).startsWith("/api/registers") &&
      ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );

function serve(options: { hasTransactions?: boolean; nameTaken?: boolean } = {}) {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/stock-locations") return Promise.resolve(json(200, locations));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, accounts));
    if (url === "/api/registers" && method === "GET") return Promise.resolve(json(200, [register]));
    if (url === "/api/registers" && method === "POST") {
      if (options.nameTaken) {
        return Promise.resolve(
          json(409, { status: 409, traceId: "t", errors: { name: ["nameTaken"] } }),
        );
      }
      return Promise.resolve(json(201, { ...register, id: "r2" }, { ETag: '"2"' }));
    }
    if (url === "/api/registers/r1" && method === "GET") {
      return Promise.resolve(
        json(
          200,
          {
            ...register,
            hasTransactions: options.hasTransactions ?? false,
            created: { at: "2026-11-01T09:00:00Z" },
            lastChanged: { at: "2026-11-01T09:00:00Z" },
          },
          { ETag: '"1"' },
        ),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

async function openAddDialog() {
  await userEvent.click(await screen.findByRole("button", { name: t("registers.add") }));
  return screen.findByRole("dialog");
}

describe("Kasse form dialog (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers only active locations for the register", async () => {
    serve();
    renderAt("/admin/kassen");
    await openAddDialog();

    const location = screen.getByRole("combobox", {
      name: new RegExp(`^${t("registers.form.location")}`),
    });
    expect(await optionTextsOf(location)).toEqual(["Laden", "Lager"]);
  });

  it("offers only active asset accounts (2000 to 2999), never proceeds accounts", async () => {
    serve();
    renderAt("/admin/kassen");
    await openAddDialog();

    const account = screen.getByRole("combobox", {
      name: new RegExp(`^${t("registers.form.account")}`),
    });
    const texts = await optionTextsOf(account);
    expect(texts).toEqual(["2700 – Kasse 2700"]);
    expect(texts.join(" ")).not.toContain("4020");
  });

  it("creates the register with name, location and account and closes the dialog", async () => {
    serve();
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();

    await userEvent.type(
      screen.getByRole("textbox", { name: t("registers.form.name") }),
      "  Kasse Neu  ",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.location")}`) }),
      "Lager",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.account")}`) }),
      "2700 – Kasse 2700",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(calls("POST")).toHaveLength(1));
    const body = JSON.parse((calls("POST")[0]![1] as RequestInit).body as string);
    expect(body).toEqual({
      name: "Kasse Neu",
      locationId: "l2",
      accountId: "a1",
      cardTerminalId: null,
      receiptPrinterId: null,
    });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("shows the name conflict on the name field", async () => {
    serve({ nameTaken: true });
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();

    await userEvent.type(
      screen.getByRole("textbox", { name: t("registers.form.name") }),
      "Kasse Eingang",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.location")}`) }),
      "Laden",
    );
    await chooseOption(
      screen.getByRole("combobox", { name: new RegExp(`^${t("registers.form.account")}`) }),
      "2700 – Kasse 2700",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(await within(dialog).findByText(t("registers.refusal.nameTaken"))).toBeTruthy();
  });

  it("disables the account with the hint once the register has transactions", async () => {
    serve({ hasTransactions: true });
    renderAt("/admin/kassen/r1");
    await userEvent.click(await screen.findByRole("button", { name: /bearbeiten/ }));
    const dialog = await screen.findByRole("dialog");

    const account = within(dialog).getByRole("combobox", {
      name: new RegExp(`^${t("registers.form.account")}`),
    });
    expect(
      account.hasAttribute("disabled") || account.getAttribute("aria-disabled") === "true",
    ).toBe(true);
    expect(within(dialog).getByText(t("registers.form.accountLocked"))).toBeTruthy();
  });
});
