import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { chooseOption, optionTextsOf } from "../../selectHelpers";
import { json, notFound, renderAt, text } from "../../detailsTestUtils";

// Contract (ui-routes.md "Admin: Kassa › Stammdaten (changed)", feature 012): the form gains "Bondrucker", a
// SearchableSelect of every printer of type "Bondrucker" with its status in text (optional); with none set up,
// "Noch kein Bondrucker angelegt." with a link to "Drucker". The register sends `receiptPrinterId` (or null); a refusal
// `notReceiptPrinter` reads "Der gewählte Drucker ist kein Bondrucker.". The details show "Bondrucker" with a link to
// the printer and its status.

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

const theke = {
  id: "p3",
  name: "Bondrucker Theke",
  model: "TSP143",
  type: "receipt",
  isDefault: false,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
};
const lager = {
  ...theke,
  id: "p4",
  name: "Bondrucker Lager",
  status: "noLabels",
  available: false,
};
const laden = {
  id: "p1",
  name: "Laden",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
};

const register = {
  id: "r1",
  name: "Kasse Eingang",
  location: { id: "l1", name: "Laden", isActive: true },
  account: { id: "a1", accountNumber: 2700, name: "Kasse 2700", kind: "asset", isActive: true },
  isActive: true,
  balance: 0,
  dayStatus: "none",
  hasTransactions: false,
  receiptPrinter: { id: "p3", name: "Bondrucker Theke", status: "ready" },
  etag: '"1"',
};

/** The register as the details page reads it (`RegisterDetails`): master data, stamps and the Bondrucker. */
const details = { ...register, hasTransactions: true };
const stamp = { at: "2026-11-01T09:00:00+01:00", by: "Erika Muster" };

const fetchMock = vi.fn();
let printers: unknown[] = [];
let postResponse: () => Response;

const calls = (method: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      String(url).startsWith("/api/registers") &&
      ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );

function serve(options: { detail?: unknown } = {}) {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/stock-locations") return Promise.resolve(json(200, locations));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, accounts));
    if (url === "/api/printers") return Promise.resolve(json(200, printers));
    if (url === "/api/registers" && method === "GET") return Promise.resolve(json(200, [register]));
    if (url === "/api/registers" && method === "POST") return Promise.resolve(postResponse());
    if (url === "/api/registers/r1" && method === "GET") {
      return Promise.resolve(
        json(200, options.detail ?? { ...details, created: stamp, lastChanged: stamp }, {
          ETag: '"1"',
        }),
      );
    }
    if (url === "/api/registers/r1/history") return Promise.resolve(json(200, []));
    return Promise.resolve(notFound());
  });
}

async function openAddDialog() {
  await userEvent.click(await screen.findByRole("button", { name: t("registers.add") }));
  return screen.findByRole("dialog");
}

/** Fills the required fields of the add form (name, location, account). */
async function fillRequired(dialog: HTMLElement) {
  await userEvent.type(
    within(dialog).getByRole("textbox", { name: t("registers.form.name") }),
    "Kasse Neu",
  );
  await chooseOption(
    within(dialog).getByRole("combobox", { name: new RegExp(`^${t("registers.form.location")}`) }),
    "Laden",
  );
  await chooseOption(
    within(dialog).getByRole("combobox", { name: new RegExp(`^${t("registers.form.account")}`) }),
    "2700 – Kasse 2700",
  );
}

const bondrucker = (dialog: HTMLElement) =>
  within(dialog).getByRole("combobox", { name: /^Bondrucker/ });

describe("Bondrucker field in the Kasse form (feature 012)", () => {
  beforeEach(() => {
    setViewport(false);
    printers = [theke, lager, laden];
    postResponse = () => json(201, { ...register, id: "r2" }, { ETag: '"2"' });
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists only receipt printers, each with its status in text", async () => {
    serve();
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();

    const texts = await optionTextsOf(bondrucker(dialog));
    expect(texts).toHaveLength(2);
    expect(texts.find((option) => option.includes("Bondrucker Theke"))).toContain("Bereit");
    expect(texts.find((option) => option.includes("Bondrucker Lager"))).toContain("Kein Papier");
    expect(texts.join(" ")).not.toContain("Laden");
  });

  it("says that no Bondrucker is set up, with a link to Drucker", async () => {
    printers = [laden];
    serve();
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();

    expect(within(dialog).getByText("Noch kein Bondrucker angelegt.")).toBeTruthy();
    expect(within(dialog).getByRole("link", { name: "Drucker" }).getAttribute("href")).toBe(
      "/admin/drucker",
    );
  });

  it("sends the chosen receipt printer as receiptPrinterId", async () => {
    serve();
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();
    await fillRequired(dialog);
    await chooseOption(bondrucker(dialog), "Bondrucker Theke");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(calls("POST")).toHaveLength(1));
    const body = JSON.parse((calls("POST")[0]![1] as RequestInit).body as string);
    expect(body).toEqual({
      name: "Kasse Neu",
      locationId: "l1",
      accountId: "a1",
      cardTerminalId: null,
      receiptPrinterId: "p3",
    });
  });

  it("sends null as receiptPrinterId when no receipt printer is chosen", async () => {
    serve();
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();
    await fillRequired(dialog);
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(calls("POST")).toHaveLength(1));
    const body = JSON.parse((calls("POST")[0]![1] as RequestInit).body as string);
    expect(body.receiptPrinterId).toBeNull();
  });

  it("names the refusal notReceiptPrinter at the Bondrucker field", async () => {
    postResponse = () =>
      json(400, {
        status: 400,
        traceId: "t",
        errors: { receiptPrinterId: ["notReceiptPrinter"] },
      });
    serve();
    renderAt("/admin/kassen");
    const dialog = await openAddDialog();
    await fillRequired(dialog);
    await chooseOption(bondrucker(dialog), "Bondrucker Theke");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(
      await within(dialog).findByText("Der gewählte Drucker ist kein Bondrucker."),
    ).toBeTruthy();
    expect(dialog.hasAttribute("open")).toBe(true);
  });

  it("has no accessibility violations with the Bondrucker field", async () => {
    serve();
    renderAt("/admin/kassen");
    await openAddDialog();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("Bondrucker of a register on its details page (feature 012)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the Bondrucker with a link to the printer and its status", async () => {
    serve();
    renderAt("/admin/kassen/r1");
    await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" });

    const link = screen.getByRole("link", { name: "Bondrucker Theke" });
    expect(link.getAttribute("href")).toBe("/admin/drucker/p3");
    expect(text(screen.getByRole("main"))).toContain("Bondrucker");
    expect(text(screen.getByRole("main"))).toContain("Bereit");
  });

  it("shows Kein Papier for a Bondrucker without paper", async () => {
    serve({
      detail: {
        ...details,
        created: stamp,
        lastChanged: stamp,
        receiptPrinter: { id: "p3", name: "Bondrucker Theke", status: "noLabels" },
      },
    });
    renderAt("/admin/kassen/r1");
    await screen.findByRole("heading", { level: 1, name: "Kasse Eingang" });

    expect(text(screen.getByRole("main"))).toContain("Kein Papier");
  });
});
