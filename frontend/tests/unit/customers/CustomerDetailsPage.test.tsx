import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer details"; openapi `getCustomer`, `getCustomerHistory`):
//   - `/kunden/:id` (permission `customers.view`); browser title "{Nachname} {Vorname} – KILIAN".
//   - Groups (h2): Person, Adresse, Kontakt, Kundenkarte (number in digits and as a barcode image, Rabattstufe),
//     Umsatz ("Gesamtumsatz {€}" and "{n} Verkäufe"); collapsible "Verlauf" (collapsed on opening, loaded on page load).
//   - Header action "Bearbeiten".

const ID = "0195f6a0-0000-7000-8000-000000000001";
const ROUTE = `/kunden/${ID}`;
const GOLD = "00000000-0000-0000-0000-0000000000d1";

const editor: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.customers.view",
    "customers.view",
    "customers.edit",
  ] as CurrentUser["permissions"],
};

/** A holder of customers.edit who may also print labels (labels.print). */
const printer: CurrentUser = {
  ...editor,
  permissions: [...editor.permissions, "labels.print"] as CurrentUser["permissions"],
};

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
  discountLevel: { id: GOLD, name: "Gold", percent: 10 },
  revenue: 123.45,
  salesCount: 3,
  hasSales: true,
  lastSaleAt: "2026-03-04T14:05:00Z",
  created: stamp,
  changed: stamp,
};

const history = [
  {
    id: 2,
    event: "Changed",
    occurredAt: "2026-03-04T14:05:00Z",
    by: "Max Beispiel",
    changes: [{ field: "email", old: null, new: "erika@example.test" }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: "2026-03-01T09:00:00Z",
    by: "Erika Muster",
    changes: [{ field: "lastName", old: null, new: "Muster" }],
  },
];

const fetchMock = vi.fn();

function serve() {
  fetchMock.mockImplementation((url: string) => {
    const { pathname } = new URL(url, "http://localhost");
    if (pathname === `/api/customers/${ID}`)
      return Promise.resolve(json(200, customer, { ETag: '"1"' }));
    if (pathname === `/api/customers/${ID}/history`) return Promise.resolve(json(200, history));
    if (pathname === `/api/customers/${ID}/sales`)
      return Promise.resolve(json(200, { items: [], page: 1, pageSize: 50, total: 0 }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

describe("Customer details (US1, basic)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the title and the groups Person, Adresse, Kontakt, Kundenkarte and Umsatz", async () => {
    serve();
    renderAt(ROUTE, editor);

    expect(await screen.findByRole("heading", { level: 1, name: "Muster Erika" })).toBeTruthy();
    await waitFor(() => expect(document.title).toBe("Muster Erika – KILIAN"));
    for (const group of ["Person", "Adresse", "Kontakt", "Kundenkarte", "Umsatz"]) {
      expect(screen.getByRole("heading", { level: 2, name: group })).toBeTruthy();
    }
    const groupText = (title: string) =>
      text(screen.getByRole("heading", { level: 2, name: title }).closest("section")!);
    expect(groupText("Person")).toContain("Erika");
    expect(groupText("Person")).toContain("Muster");
    expect(groupText("Adresse")).toMatch(/Hauptstraße\s*12/);
    expect(groupText("Adresse")).toMatch(/1010\s*Wien/);
    expect(groupText("Kontakt")).toContain("erika@example.test");
    expect(groupText("Kontakt")).toContain("+43 1 234567");
    // The euro amount has a non-breaking space; the text helper folds whitespace, so the expectation folds it too.
    expect(groupText("Umsatz")).toContain(`Gesamtumsatz ${formatEuro(123.45).replace(/\s/g, " ")}`);
    expect(groupText("Umsatz")).toContain("3 Verkäufe");
  });

  it("shows the card number in digits with the barcode image and the level", async () => {
    serve();
    renderAt(ROUTE, editor);
    await screen.findByRole("heading", { level: 1, name: "Muster Erika" });

    const card = screen.getByRole("heading", { level: 2, name: "Kundenkarte" }).closest("section")!;
    expect(text(card)).toContain("2147391 12345 6");
    expect(text(card)).toContain("Gold");
    expect(within(card).getByRole("img", { name: /Strichcode/ })).toBeTruthy();
  });

  it("offers Bearbeiten in the header", async () => {
    serve();
    renderAt(ROUTE, editor);
    await screen.findByRole("heading", { level: 1, name: "Muster Erika" });

    const edit = screen.getByRole("link", { name: "Bearbeiten" });
    expect(edit.getAttribute("href")).toBe(`${ROUTE}/bearbeiten`);
  });

  it("has a collapsed Verlauf that is loaded on page load and expands to the entries", async () => {
    serve();
    renderAt(ROUTE, editor);
    await screen.findByRole("heading", { level: 1, name: "Muster Erika" });

    const toggle = screen.getByRole("button", { name: "Verlauf" });
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain(
      `/api/customers/${ID}/history`,
    );

    await userEvent.click(toggle);

    expect(toggle.getAttribute("aria-expanded")).toBe("true");
    const rows = await within(toggle.closest("section")!).findAllByRole("listitem");
    expect(rows.map((row) => text(row))).toHaveLength(2);
  });

  it("has no accessibility violations", async () => {
    serve();
    renderAt(ROUTE, editor);
    await screen.findByRole("heading", { level: 1, name: "Muster Erika" });

    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("offers Kundenkarte drucken in the header for labels.print on an active customer", async () => {
    serve();
    renderAt(ROUTE, printer);
    await screen.findByRole("heading", { level: 1, name: "Muster Erika" });

    expect(screen.getByRole("button", { name: "Kundenkarte drucken" })).toBeTruthy();
  });

  it("does not offer Kundenkarte drucken without labels.print", async () => {
    serve();
    renderAt(ROUTE, editor);
    await screen.findByRole("heading", { level: 1, name: "Muster Erika" });

    expect(screen.queryByRole("button", { name: "Kundenkarte drucken" })).toBeNull();
  });

  it("does not offer Kundenkarte drucken for a deactivated customer", async () => {
    fetchMock.mockImplementation((url: string) => {
      const { pathname } = new URL(url, "http://localhost");
      if (pathname === `/api/customers/${ID}`)
        return Promise.resolve(json(200, { ...customer, status: "deactivated" }, { ETag: '"1"' }));
      if (pathname === `/api/customers/${ID}/history`) return Promise.resolve(json(200, history));
      if (pathname === `/api/customers/${ID}/sales`)
        return Promise.resolve(json(200, { items: [], page: 1, pageSize: 50, total: 0 }));
      return Promise.resolve(new Response(null, { status: 404 }));
    });
    renderAt(ROUTE, printer);
    expect(await screen.findByText("Deaktiviert")).toBeTruthy();

    expect(screen.queryByRole("button", { name: "Kundenkarte drucken" })).toBeNull();
  });
});
