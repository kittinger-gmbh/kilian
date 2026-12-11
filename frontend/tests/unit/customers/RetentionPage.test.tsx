import { screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Retention"; openapi `listCustomersDueForRetention`):
//   - `/admin/kunden-aufbewahrung` (permission `customers.manage`); browser title "Aufbewahrungsfristen – KILIAN";
//     reached from the admin index tile "Aufbewahrungsfristen".
//   - Intro: "Kunden ohne Verkauf seit drei Jahren werden am Tag des Fristendes automatisch anonymisiert oder gelöscht."
//   - Table: Kunde (link to the details), Letzter Verkauf, Fällig am ("Aufbewahrungsfrist bis" date, dd.mm.yyyy),
//     Aktion ("wird anonymisiert" / "wird gelöscht"); rows arrive ordered by due date from the server.
//   - Empty: "In den nächsten 30 Tagen ist kein Kunde fällig."
//   - Users without customers.manage get the forbidden page and no request.

const fetchMock = vi.fn();

const ADMIN_PERMISSIONS = [
  "sections.start.view",
  "sections.customers.view",
  "customers.view",
  "customers.edit",
  "customers.manage",
] as const;

const admin: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: [...ADMIN_PERMISSIONS] as CurrentUser["permissions"],
};

const editor: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.customers.view",
    "customers.view",
    "customers.edit",
  ] as CurrentUser["permissions"],
};

const stamp = { at: "2026-03-01T09:00:00Z", by: "Erika Muster" };

const summary = (id: string, displayName: string, hasSales: boolean) => ({
  id,
  number: hasSales ? 7 : 8,
  status: "active",
  displayName,
  firstName: displayName.split(" ")[1],
  lastName: displayName.split(" ")[0],
  street: "Hauptstraße",
  houseNumber: "12",
  plz: "1010",
  place: "Wien",
  email: "kunde@example.test",
  phone: "+43 1 234567",
  cardNumber: "2147391123456",
  discountLevel: null,
  revenue: 0,
  salesCount: hasSales ? 1 : 0,
  hasSales,
  lastSaleAt: hasSales ? "2026-03-04T12:00:00Z" : null,
  retentionDueOn: null,
  created: stamp,
  changed: stamp,
});

const SALES_ID = "0195f6a0-0000-7000-8000-00000000000a";
const NOSALES_ID = "0195f6a0-0000-7000-8000-00000000000b";

/** The due list as GET /api/customers/retention-due answers it: by due date, each with its action. */
const dueList = [
  {
    customer: summary(SALES_ID, "Muster Erika", true),
    dueOn: "2029-03-04",
    action: "anonymise",
    lastSaleAt: "2026-03-04T12:00:00Z",
  },
  {
    customer: summary(NOSALES_ID, "Beispiel Max", false),
    dueOn: "2029-03-20",
    action: "delete",
    lastSaleAt: null,
  },
];

/** Serves the due list; `list` overrides the answer. */
function serve(list: () => Response = () => json(200, dueList)) {
  fetchMock.mockImplementation((url: string) => {
    const { pathname } = new URL(url, "http://localhost");
    if (pathname === "/api/customers/retention-due") return Promise.resolve(list());
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const dueCalls = () =>
  fetchMock.mock.calls.filter(
    ([url]) => new URL(String(url), "http://localhost").pathname === "/api/customers/retention-due",
  );

/** The data rows of the retention table (header excluded), as cell texts. */
function rowTexts(): string[][] {
  const table = screen.getByRole("table");
  return within(table)
    .getAllByRole("row")
    .slice(1)
    .map((row) =>
      within(row)
        .getAllByRole("cell")
        .map((cell) => text(cell)),
    );
}

describe("Retention page (US5, FR-046b)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the heading, the intro text and the browser title", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", admin);

    expect(
      await screen.findByRole("heading", { level: 1, name: "Aufbewahrungsfristen" }),
    ).toBeTruthy();
    await waitFor(() => expect(document.title).toBe("Aufbewahrungsfristen – KILIAN"));
    expect(
      screen.getByText(
        "Kunden ohne Verkauf seit drei Jahren werden am Tag des Fristendes automatisch anonymisiert oder gelöscht.",
      ),
    ).toBeTruthy();
  });

  it("loads the due list once for the Admin", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", admin);

    await screen.findByRole("table");
    await waitFor(() => expect(dueCalls()).toHaveLength(1));
  });

  it("shows the columns Kunde, Letzter Verkauf, Fällig am and Aktion", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", admin);
    const table = await screen.findByRole("table");

    const headers = within(table)
      .getAllByRole("columnheader")
      .map((header) => text(header));
    expect(headers).toEqual(["Kunde", "Letzter Verkauf", "Fällig am", "Aktion"]);
  });

  it("lists each customer as a link with the last sale, the due date and the action", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", admin);
    await screen.findByRole("table");

    const link = screen.getByRole("link", { name: "Muster Erika" });
    expect(link.getAttribute("href")).toBe(`/kunden/${SALES_ID}`);

    const rows = rowTexts();
    expect(rows).toHaveLength(2);
    // Vienna dates: the due date is the last sale plus three calendar years, shown as dd.mm.yyyy.
    expect(rows[0]).toEqual(["Muster Erika", "04.03.2026", "04.03.2029", "wird anonymisiert"]);
    expect(rows[1]).toEqual(["Beispiel Max", "—", "20.03.2029", "wird gelöscht"]);
  });

  it("keeps the server order by due date", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", admin);
    await screen.findByRole("table");

    const names = rowTexts().map((row) => row[0]);
    expect(names).toEqual(["Muster Erika", "Beispiel Max"]);
  });

  it("shows the empty text when no customer is due within 30 days", async () => {
    serve(() => json(200, []));
    renderAt("/admin/kunden-aufbewahrung", admin);

    expect(await screen.findByText("In den nächsten 30 Tagen ist kein Kunde fällig.")).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("gives users without customers.manage the forbidden page and no request", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", editor);

    await waitFor(() =>
      expect(screen.queryByRole("heading", { level: 1, name: "Aufbewahrungsfristen" })).toBeNull(),
    );
    expect(dueCalls()).toHaveLength(0);
  });

  it("has no accessibility violations with the due list", async () => {
    serve();
    renderAt("/admin/kunden-aufbewahrung", admin);
    await screen.findByRole("table");

    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no accessibility violations with the empty state", async () => {
    serve(() => json(200, []));
    renderAt("/admin/kunden-aufbewahrung", admin);
    await screen.findByText("In den nächsten 30 Tagen ist kein Kunde fällig.");

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
