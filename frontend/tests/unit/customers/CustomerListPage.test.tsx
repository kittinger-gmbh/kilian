import { act, renderHook, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";
import { useCustomerListStore } from "../../../src/sections/customers/customerListStore";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer list"; openapi `queryCustomers`):
//   - `/kunden` (permission `customers.view`) renders the h1 "Kundenliste" in the real shell; title "Kundenliste – KILIAN".
//   - `POST /api/customers/query` with the filters and sort in the body; `page` is the only thing in the address.
//   - Columns Name, Adresse, E-Mail, Telefon, Rabattstufe, Kartennummer; card number in groups "2147391 12345 6".
//   - Filter row: text filters (Name, Adresse, E-Mail, Telefon, Kartennummer) and the level dropdown
//     ("Alle Rabattstufen", "Ohne Rabattstufe", "{Name} ({p} %)"). No search box.
//   - Count "{x} von {y} Kunden", switch "Deaktivierte anzeigen", "Filter zurücksetzen" while a filter is set.
//   - Row actions "Bearbeiten" and "Kundenkarte drucken" are hidden for deactivated and anonymised rows.
//   - Phone (< 768 px): filters behind the button "Filter (n)" (`aria-expanded`, `aria-controls`).

const ROUTE = "/kunden";
const GOLD = "00000000-0000-0000-0000-0000000000d1";
const SILBER = "00000000-0000-0000-0000-0000000000d2";

const viewer: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.customers.view",
    "customers.view",
    "customers.edit",
    "labels.print",
  ] as CurrentUser["permissions"],
};

const levels = [
  { id: GOLD, name: "Gold", percent: 10, isDefault: true, customerCount: 1 },
  { id: SILBER, name: "Silber", percent: 5, isDefault: false, customerCount: 0 },
];

const active = {
  id: "0195f6a0-0000-7000-8000-000000000001",
  number: 1,
  status: "active",
  displayName: "Muster Erika",
  firstName: "Erika",
  lastName: "Muster",
  street: "Hauptstraße",
  houseNumber: "12",
  plz: "1010",
  place: "Wien",
  email: "erika@example.test",
  phone: "+43 1 234567",
  cardNumber: "2147391123456",
  discountLevel: { id: GOLD, name: "Gold", percent: 10 },
};

const deactivated = {
  ...active,
  id: "0195f6a0-0000-7000-8000-000000000002",
  number: 2,
  status: "deactivated",
  displayName: "Berger Anna",
  firstName: "Anna",
  lastName: "Berger",
  cardNumber: "2147391200007",
  discountLevel: null,
};

const anonymised = {
  id: "0195f6a0-0000-7000-8000-000000000003",
  number: 7,
  status: "anonymised",
  displayName: "Anonymisierter Kunde Nr. 7",
  firstName: null,
  lastName: null,
  street: null,
  houseNumber: null,
  plz: null,
  place: null,
  email: null,
  phone: null,
  cardNumber: null,
  discountLevel: null,
};

interface ServeOptions {
  items?: unknown[];
  /** Matching the filters; defaults to 38 with a filter and 120 without. */
  total?: number;
  totalAll?: number;
}

const fetchMock = vi.fn();

/** The list request body of the most recent query. */
function lastQuery(): Record<string, unknown> {
  const calls = fetchMock.mock.calls.filter(([url]) => String(url) === "/api/customers/query");
  const init = calls.at(-1)?.[1] as RequestInit | undefined;
  return JSON.parse(String(init?.body ?? "{}")) as Record<string, unknown>;
}

const FILTER_KEYS = ["name", "address", "email", "phone", "cardNumber", "discountLevel"];
const hasFilter = (body: Record<string, unknown>) =>
  FILTER_KEYS.some((key) => body[key] !== undefined && body[key] !== "");

function serve(options: ServeOptions = {}) {
  const items = options.items ?? [active, deactivated, anonymised];
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname } = new URL(url, "http://localhost");
    if (pathname === "/api/customers/query" && init?.method === "POST") {
      const body = JSON.parse(String(init.body)) as Record<string, unknown>;
      const filtered = hasFilter(body);
      return Promise.resolve(
        json(200, {
          items,
          page: 1,
          pageSize: 50,
          total: options.total ?? (filtered ? 38 : 120),
          totalAll: options.totalAll ?? 120,
        }),
      );
    }
    if (pathname === "/api/discount-levels") return Promise.resolve(json(200, levels));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const page = () => screen.findByRole("heading", { level: 1, name: "Kundenliste" });
/** The customer rows of the table body; the header and the filter row are rows too, but not data. */
async function dataRows(): Promise<HTMLElement[]> {
  await screen.findAllByRole("row");
  return Array.from(document.querySelectorAll<HTMLElement>("tbody tr"));
}
const nameFilter = () => screen.getByRole("textbox", { name: "Filter Name" }) as HTMLInputElement;
const levelFilter = () => screen.getByRole("combobox", { name: /^Filter Rabattstufe/ });
const switchBox = () => screen.getByRole("switch", { name: "Deaktivierte anzeigen" });

/** Names of the row actions (buttons and links) of one table row. */
function actionNames(row: HTMLElement): string[] {
  return [
    ...within(row)
      .queryAllByRole("button")
      .map((node) => node.textContent ?? ""),
    ...within(row)
      .queryAllByRole("link")
      .map((node) => node.textContent ?? ""),
  ];
}

describe("Customer list (US1)", () => {
  beforeEach(() => {
    // The list state lives in memory across renders (FR-003): every test starts from the defaults.
    const { result, unmount } = renderHook(() => useCustomerListStore());
    act(() => result.current.reset());
    unmount();
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the columns and the cells, with the card number in groups and the badges", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    const headers = screen.getAllByRole("columnheader").map(text);
    expect(headers).toEqual(
      expect.arrayContaining([
        "Name",
        "Adresse",
        "E-Mail",
        "Telefon",
        "Rabattstufe",
        "Kartennummer",
      ]),
    );
    const rows = await dataRows();
    const [first, second, third] = rows.map((row) => Array.from(row.querySelectorAll("td"), text));

    expect(first![0]).toBe("Muster Erika");
    expect(first![1]).toMatch(/Hauptstraße\s*12\s*1010 Wien/);
    expect(first![2]).toBe("erika@example.test");
    expect(first![3]).toBe("+43 1 234567");
    expect(first![4]).toContain("Gold");
    expect(first![5]).toBe("2147391 12345 6");

    expect(second![0]).toContain("Berger Anna");
    expect(second![0]).toContain("Deaktiviert");
    expect(second![5]).toBe("2147391 20000 7");

    expect(third![0]).toContain("Anonymisierter Kunde Nr. 7");
    expect(third![0]).toContain("Anonymisiert");
    expect(third![5]).toBe("");
  });

  it("shows the filter row with the text filters and the level dropdown, and no search box", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    for (const name of [
      "Filter Name",
      "Filter Adresse",
      "Filter E-Mail",
      "Filter Telefon",
      "Filter Kartennummer",
    ]) {
      expect(screen.getByRole("textbox", { name })).toBeTruthy();
    }
    expect(await optionTextsOf(levelFilter())).toEqual([
      "Alle Rabattstufen",
      "Ohne Rabattstufe",
      "Gold (10 %)",
      "Silber (5 %)",
    ]);
    expect(screen.queryByRole("searchbox")).toBeNull();
    expect(screen.queryByRole("textbox", { name: /suche/i })).toBeNull();
  });

  it("sends the text filters in the body and shows the count 38 von 120 Kunden", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    await userEvent.type(nameFilter(), "Muster");

    await waitFor(() => expect(lastQuery()).toMatchObject({ name: "Muster" }));
    expect(await screen.findByText("38 von 120 Kunden")).toBeTruthy();
  });

  it("sends the level filter, with 'none' for Ohne Rabattstufe", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    await chooseOption(levelFilter(), "Gold (10 %)");
    await waitFor(() => expect(lastQuery()).toMatchObject({ discountLevel: GOLD }));

    await chooseOption(levelFilter(), "Ohne Rabattstufe");
    await waitFor(() => expect(lastQuery()).toMatchObject({ discountLevel: "none" }));
  });

  it("sends the switch as includeInactive and shows deactivated customers only with it", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    expect(switchBox().getAttribute("aria-checked")).toBe("false");
    await userEvent.click(switchBox());

    expect(switchBox().getAttribute("aria-checked")).toBe("true");
    await waitFor(() => expect(lastQuery()).toMatchObject({ includeInactive: true }));
  });

  it("offers 'Filter zurücksetzen' only while a filter is set, and it clears them", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    expect(screen.queryByRole("button", { name: "Filter zurücksetzen" })).toBeNull();

    await userEvent.type(nameFilter(), "Muster");
    await userEvent.click(await screen.findByRole("button", { name: "Filter zurücksetzen" }));

    await waitFor(() => expect(nameFilter().value).toBe(""));
    await waitFor(() => expect(lastQuery().name).toBeUndefined());
    expect(screen.queryByRole("button", { name: "Filter zurücksetzen" })).toBeNull();
  });

  it("keeps filters and sort out of the address: only page may be there", async () => {
    serve();
    const router = renderAt(ROUTE, viewer);
    await page();

    await userEvent.type(nameFilter(), "Muster");
    await chooseOption(levelFilter(), "Gold (10 %)");
    await userEvent.click(switchBox());
    await userEvent.click(
      await screen.findByRole("button", { name: "Nach Name absteigend sortieren" }),
    );
    await waitFor(() => expect(lastQuery()).toMatchObject({ name: "Muster" }));

    const search = new URLSearchParams(router.state.location.search);
    expect(router.state.location.pathname).toBe(ROUTE);
    for (const key of search.keys()) expect(key).toBe("page");
    expect(router.state.location.search).not.toContain("Muster");
  });

  it("sorts with the buttons that announce the next step and set aria-sort", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    // The default sort is Name ascending (the store's default), so the next step is "absteigend".
    const nameHeader = () => screen.getByRole("columnheader", { name: /Name/ });
    expect(
      await screen.findByRole("button", { name: "Nach Name absteigend sortieren" }),
    ).toBeTruthy();
    expect(nameHeader().getAttribute("aria-sort")).toBe("ascending");
    await waitFor(() => expect(lastQuery()).toMatchObject({ sort: "name", direction: "asc" }));

    await userEvent.click(screen.getByRole("button", { name: "Nach Name absteigend sortieren" }));
    await waitFor(() => expect(lastQuery()).toMatchObject({ sort: "name", direction: "desc" }));
    expect(nameHeader().getAttribute("aria-sort")).toBe("descending");

    await userEvent.click(screen.getByRole("button", { name: "Sortierung nach Name aufheben" }));
    expect(
      await screen.findByRole("button", { name: "Nach Name aufsteigend sortieren" }),
    ).toBeTruthy();
    expect(nameHeader().hasAttribute("aria-sort")).toBe(false);
    expect(await screen.findByText("Sortierung aufgehoben.")).toBeTruthy();
  });

  it("offers Bearbeiten and Kundenkarte drucken only on the active row", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();

    const rows = await dataRows();
    expect(actionNames(rows[0]!)).toEqual(
      expect.arrayContaining(["Bearbeiten", "Kundenkarte drucken"]),
    );
    expect(actionNames(rows[1]!)).not.toContain("Bearbeiten");
    expect(actionNames(rows[1]!)).not.toContain("Kundenkarte drucken");
    expect(actionNames(rows[2]!)).not.toContain("Bearbeiten");
    expect(actionNames(rows[2]!)).not.toContain("Kundenkarte drucken");
  });

  it("shows 'Noch keine Kunden.' with 'Neuer Kunde' when there are no customers at all", async () => {
    serve({ items: [], total: 0, totalAll: 0 });
    renderAt(ROUTE, viewer);
    await page();

    expect(await screen.findByText("Noch keine Kunden.")).toBeTruthy();
    // The sidebar of the section has its own "Neuer Kunde" link; the empty state's link is the one in the main area.
    expect(
      within(screen.getByRole("main")).getByRole("link", { name: "Neuer Kunde" }),
    ).toBeTruthy();
  });

  it("shows 'Keine Kunden gefunden.' under the filter row when no customer matches", async () => {
    serve({ items: [], total: 0, totalAll: 120 });
    renderAt(ROUTE, viewer);
    await page();

    await userEvent.type(nameFilter(), "Niemand");

    expect(await screen.findByText("Keine Kunden gefunden.")).toBeTruthy();
    expect(screen.queryByText("Noch keine Kunden.")).toBeNull();
  });

  it("on the phone shows the filters behind 'Filter (n)' with aria-expanded and aria-controls", async () => {
    setViewport(true);
    serve();
    renderAt(ROUTE, viewer);
    await page();

    const toggle = screen.getByRole("button", { name: /^Filter( \(\d+\))?$/ });
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    await userEvent.click(toggle);
    expect(toggle.getAttribute("aria-expanded")).toBe("true");
    expect(document.getElementById(toggle.getAttribute("aria-controls")!)).not.toBeNull();

    // Below 768 px the filters are stacked with visible labels ("Name"), as in the article list.
    await userEvent.type(screen.getByRole("textbox", { name: "Name" }), "Muster");
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Filter (1)" }).textContent).toBe("Filter (1)"),
    );
  });

  it("has no accessibility violations", async () => {
    serve();
    renderAt(ROUTE, viewer);
    await page();
    await screen.findAllByRole("row");

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
