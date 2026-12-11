import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer details"; openapi `listCustomerSales`, `CustomerDetails`):
//   - Group "Umsatz": "Gesamtumsatz {€}", "{n} Verkäufe"; Admins also "Aufbewahrungsfrist bis {TT.MM.JJJJ}" (retentionDueOn).
//   - Collapsible "Verkäufe" (count in the heading, collapsed on opening, loaded on page load): table Datum/Uhrzeit, Kassa, Nr., Art,
//     Summe, Kundenrabatt; "Storniert" tag; 50 per page; rows open the receipt details; empty text when no sale is linked.

const ID = "0195f6a0-0000-7000-8000-000000000001";
const ROUTE = `/kunden/${ID}`;
const REGISTER = "00000000-0000-0000-0000-0000000000e1";
const SALE = "0195f6a0-0000-7000-8000-0000000000a1";
const SOLD_AND_CANCELLED = "0195f6a0-0000-7000-8000-0000000000a2";
const CANCELLATION = "0195f6a0-0000-7000-8000-0000000000a3";

const stamp = { at: "2026-03-01T09:00:00Z", by: "Erika Muster" };

const customer = {
  id: ID,
  number: 7,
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
  discountLevel: null,
  revenue: 15,
  salesCount: 2,
  hasSales: true,
  lastSaleAt: "2026-03-04T14:05:00Z",
  created: stamp,
  changed: stamp,
};

const sales = {
  items: [
    {
      id: SALE,
      kind: "sale",
      recordedAt: "2026-03-04T14:05:00Z",
      register: { id: REGISTER, name: "Kasse 1" },
      number: 12,
      total: 25.5,
      customerDiscount: 1.5,
      cancelled: false,
    },
    {
      id: SOLD_AND_CANCELLED,
      kind: "sale",
      recordedAt: "2026-03-03T10:00:00Z",
      register: { id: REGISTER, name: "Kasse 1" },
      number: 9,
      total: 10,
      customerDiscount: 0,
      cancelled: true,
    },
    {
      id: CANCELLATION,
      kind: "cancellation",
      recordedAt: "2026-03-03T11:00:00Z",
      register: { id: REGISTER, name: "Kasse 1" },
      number: 10,
      total: -10,
      customerDiscount: 0,
      cancelled: false,
    },
  ],
  page: 1,
  pageSize: 50,
  total: 3,
};

/** A user who may see the customer but not manage it (no retention line). */
const viewer: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.customers.view",
    "customers.view",
    "registers.view",
  ] as CurrentUser["permissions"],
};

const fetchMock = vi.fn();

function serve(options: { details?: object; salesPage?: object } = {}) {
  fetchMock.mockImplementation((url: string) => {
    const { pathname } = new URL(url, "http://localhost");
    if (pathname === `/api/customers/${ID}`)
      return Promise.resolve(json(200, options.details ?? customer, { ETag: '"1"' }));
    if (pathname === `/api/customers/${ID}/history`) return Promise.resolve(json(200, []));
    if (pathname === `/api/customers/${ID}/sales`)
      return Promise.resolve(json(200, options.salesPage ?? sales));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const heading = () => screen.findByRole("heading", { level: 1, name: "Muster Erika" });

/** The Verkäufe section: a collapsible whose region holds the table. */
function salesSection() {
  return screen.getByRole("button", { name: /^Verkäufe/ }).closest("section")!;
}

describe("Customer sales (US4)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows a collapsed Verkäufe section with the count, loaded on page load", async () => {
    serve();
    renderAt(ROUTE, admin);
    await heading();

    const toggle = await screen.findByRole("button", { name: "Verkäufe (3)" });
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain(
      `/api/customers/${ID}/sales?page=1`,
    );
  });

  it("lists the sales newest first with the columns, the cancelled tag and links to the receipt", async () => {
    serve();
    renderAt(ROUTE, admin);
    await heading();
    await userEvent.click(await screen.findByRole("button", { name: "Verkäufe (3)" }));

    const table = within(salesSection()).getByRole("table");
    for (const column of ["Datum/Uhrzeit", "Kassa", "Nr.", "Art", "Summe", "Kundenrabatt"]) {
      expect(within(table).getByRole("columnheader", { name: column })).toBeTruthy();
    }
    const rows = within(table).getAllByRole("row").slice(1);
    expect(rows).toHaveLength(3);
    const [saleRow, cancelledRow, cancellationRow] = rows.map((row) => row as HTMLElement);
    expect(text(saleRow!)).toContain("Kasse 1");
    expect(text(saleRow!)).toContain("Verkauf");
    expect(within(cancelledRow!).getByText("Storniert")).toBeTruthy();
    expect(text(cancelledRow!)).toContain("Verkauf");
    expect(text(cancellationRow!)).toContain("Storno");

    const link = within(saleRow!).getByRole("link");
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER}/buchungen/${SALE}`);
  });

  it("states that no sale is linked when the customer has none", async () => {
    serve({ salesPage: { items: [], page: 1, pageSize: 50, total: 0 } });
    renderAt(ROUTE, admin);
    await heading();
    await userEvent.click(await screen.findByRole("button", { name: "Verkäufe (0)" }));

    expect(text(salesSection())).toContain("Diesem Kunden sind noch keine Verkäufe zugeordnet.");
  });

  it("pages 50 sales per page", async () => {
    serve({ salesPage: { ...sales, total: 120 } });
    renderAt(ROUTE, admin);
    await heading();
    await userEvent.click(await screen.findByRole("button", { name: "Verkäufe (120)" }));

    const pager = within(salesSection()).getByRole("navigation", { name: "Seitennavigation" });
    await userEvent.click(within(pager).getByRole("button", { name: "Weiter" }));

    await waitFor(() =>
      expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain(
        `/api/customers/${ID}/sales?page=2`,
      ),
    );
  });

  it("shows the retention date to Admins", async () => {
    serve({ details: { ...customer, retentionDueOn: "2029-03-05" } });
    renderAt(ROUTE, admin);
    await heading();

    expect(screen.getByText("Aufbewahrungsfrist bis 05.03.2029")).toBeTruthy();
  });

  it("does not show the retention date without customers.manage", async () => {
    serve({ details: { ...customer, retentionDueOn: null } });
    renderAt(ROUTE, viewer);
    await heading();

    expect(screen.queryByText(/Aufbewahrungsfrist/)).toBeNull();
  });

  it("has no accessibility violations with the sales expanded", async () => {
    serve();
    renderAt(ROUTE, admin);
    await heading();
    await userEvent.click(await screen.findByRole("button", { name: "Verkäufe (3)" }));
    await within(salesSection()).findByRole("table");

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
