import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer details"; openapi `setCustomerActive`,
// `anonymiseCustomer`, `replaceCustomerCard`, `deleteCustomer`):
//   - Header actions by role and status:
//       active, with sales:    "Deaktivieren", "Bearbeiten", "Kundenkarte drucken"; Admins also "Anonymisieren", "Karte ersetzen".
//       active, without sales: "Deaktivieren", "Löschen"; Admins also "Karte ersetzen".
//       deactivated:           only "Reaktivieren", "Löschen" (no sales) or, for Admins, "Anonymisieren" (with sales);
//                              note "Deaktivierte Kunden können nicht bearbeitet werden."; no "Bearbeiten",
//                              "Kundenkarte drucken" or "Karte ersetzen".
//       anonymised:            title "Anonymisierter Kunde Nr. {n}", badge "Anonymisiert", only the groups Kundenkarte
//                              (without number), Umsatz, Verkäufe, Verlauf; no actions.
//   - Confirm "Kunde löschen?" (danger, "Löschen") and "Kunde anonymisieren?" (danger, "Anonymisieren"), both with
//     "Abbrechen"; Escape and Abbrechen send nothing.
//   - Deactivate / reactivate: PUT /api/customers/{id}/active `{ isActive }` with `If-Match`; delete: DELETE with
//     `If-Match`; anonymise: POST …/anonymise with `If-Match`.
//   - Replace card (Admin, `customers.manage`): dialog "Karte ersetzen" with the field "Kartennummer" (empty = the number
//     is generated, typed = supplied); PUT …/card `{ cardNumber }` (null when generated) with `If-Match`. A 409
//     cardNumberTaken shows "Diese Kartennummer wurde bereits vergeben." and keeps the dialog open.
//   - A 409 customerInactive / customerAnonymised on an action is shown and the page is refreshed.

const ID = "0195f6a0-0000-7000-8000-000000000001";
const ROUTE = `/kunden/${ID}`;
const GOLD = "00000000-0000-0000-0000-0000000000d1";
const NEW_CARD = "2147391200007";

const stamp = { at: "2026-03-01T09:00:00Z", by: "Sabine Probe" };

const user = (permissions: string[], role: CurrentUser["role"] = "User"): CurrentUser => ({
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Sabine Probe",
  role,
  permissions: [
    "sections.start.view",
    "sections.customers.view",
    "customers.view",
    ...permissions,
  ] as CurrentUser["permissions"],
});

/** A User who may edit (deactivate, reactivate, delete without sales). */
const editor = user(["customers.edit"]);
/** An Admin: customers.manage (anonymise with sales, replace card, retention). */
const admin = user(["customers.edit", "customers.manage"], "Admin");

type Status = "active" | "deactivated" | "anonymised";

/** The customer as GET /api/customers/{id} returns it (CustomerDetails). */
function customerFor(status: Status, hasSales: boolean) {
  const anonymised = status === "anonymised";
  return {
    id: ID,
    number: 7,
    status,
    displayName: anonymised ? "Anonymisierter Kunde Nr. 7" : "Muster Erika",
    firstName: anonymised ? null : "Erika",
    lastName: anonymised ? null : "Muster",
    street: anonymised ? null : "Hauptstraße",
    houseNumber: anonymised ? null : "12",
    plz: anonymised ? null : "1010",
    place: anonymised ? null : "Wien",
    email: anonymised ? null : "erika@example.test",
    phone: anonymised ? null : "+43 1 234567",
    cardNumber: anonymised ? null : "2147391123456",
    discountLevel: { id: GOLD, name: "Gold", percent: 10 },
    revenue: hasSales ? 123.45 : 0,
    salesCount: hasSales ? 3 : 0,
    hasSales,
    lastSaleAt: hasSales ? "2026-03-04T14:05:00Z" : null,
    created: stamp,
    changed: stamp,
  };
}

const method = (init?: RequestInit) => init?.method ?? "GET";
const ifMatch = (init?: RequestInit) => new Headers(init?.headers).get("If-Match");
const bodyOf = (init?: RequestInit) => JSON.parse(String(init?.body ?? "null"));

const fetchMock = vi.fn();

/** The fake server's customer; mutation handlers change it and answer like the API. */
let current: ReturnType<typeof customerFor>;
/** Answer for the next mutation (a PUT/POST/DELETE on the customer), if a test overrides it. */
let mutationAnswer: ((url: string, init?: RequestInit) => Response) | null;

function serve(status: Status, hasSales: boolean) {
  current = customerFor(status, hasSales);
  mutationAnswer = null;
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname } = new URL(url, "http://localhost");
    const verb = method(init);
    if (pathname === `/api/customers/${ID}` && verb === "GET")
      return Promise.resolve(json(200, current, { ETag: '"1"' }));
    if (pathname === `/api/customers/${ID}/history` && verb === "GET")
      return Promise.resolve(json(200, []));
    if (pathname === `/api/customers/${ID}/sales` && verb === "GET")
      return Promise.resolve(json(200, { items: [], page: 1, pageSize: 50, total: 0 }));
    if (mutationAnswer) return Promise.resolve(mutationAnswer(url, init));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const calls = (verb: string, pattern: RegExp) =>
  fetchMock.mock.calls.filter(
    ([url, init]) => method(init as RequestInit) === verb && pattern.test(String(url)),
  );

/** A header action (button or link) by its exact name; null when it is not offered. */
const action = (name: string) =>
  screen.queryByRole("button", { name }) ?? screen.queryByRole("link", { name });

const ACTION_NAMES = [
  "Bearbeiten",
  "Kundenkarte drucken",
  "Deaktivieren",
  "Reaktivieren",
  "Löschen",
  "Anonymisieren",
  "Karte ersetzen",
];

/** The names of the header actions that are offered on the page right now. */
const offeredActions = () => ACTION_NAMES.filter((name) => action(name) !== null);

/** Renders the details page for `who` and waits for the customer's title. */
async function openPage(who: CurrentUser) {
  renderAt(ROUTE, who);
  await screen.findByRole("heading", { level: 1 });
}

describe("Customer details actions (US5, by role and status)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers Deaktivieren, Bearbeiten and Anonymisieren/Karte ersetzen to an Admin on an active customer with sales", async () => {
    serve("active", true);
    await openPage(admin);

    expect(offeredActions()).toEqual([
      "Bearbeiten",
      "Deaktivieren",
      "Anonymisieren",
      "Karte ersetzen",
    ]);
    expect(action("Löschen")).toBeNull();
  });

  it("offers Löschen but not Anonymisieren to an Admin on an active customer without sales", async () => {
    serve("active", false);
    await openPage(admin);

    expect(action("Löschen")).not.toBeNull();
    expect(action("Anonymisieren")).toBeNull();
    expect(action("Karte ersetzen")).not.toBeNull();
  });

  it("hides Anonymisieren and Karte ersetzen from a User, who keeps Deaktivieren", async () => {
    serve("active", true);
    await openPage(editor);

    expect(action("Deaktivieren")).not.toBeNull();
    expect(action("Bearbeiten")).not.toBeNull();
    expect(action("Anonymisieren")).toBeNull();
    expect(action("Karte ersetzen")).toBeNull();
    expect(action("Löschen")).toBeNull();
  });

  it("offers a User Löschen on an active customer without sales, and nothing admin-only", async () => {
    serve("active", false);
    await openPage(editor);

    expect(action("Löschen")).not.toBeNull();
    expect(action("Anonymisieren")).toBeNull();
    expect(action("Karte ersetzen")).toBeNull();
  });

  it("offers only Reaktivieren and Anonymisieren to an Admin on a deactivated customer with sales", async () => {
    serve("deactivated", true);
    await openPage(admin);

    expect(offeredActions()).toEqual(["Reaktivieren", "Anonymisieren"]);
    expect(
      await screen.findByText("Deaktivierte Kunden können nicht bearbeitet werden."),
    ).toBeTruthy();
  });

  it("offers Reaktivieren and Löschen, not Anonymisieren, on a deactivated customer without sales", async () => {
    serve("deactivated", false);
    await openPage(admin);

    expect(offeredActions()).toEqual(["Reaktivieren", "Löschen"]);
  });

  it("offers a User only Reaktivieren on a deactivated customer with sales, with the read-only note", async () => {
    serve("deactivated", true);
    await openPage(editor);

    expect(offeredActions()).toEqual(["Reaktivieren"]);
    expect(
      await screen.findByText("Deaktivierte Kunden können nicht bearbeitet werden."),
    ).toBeTruthy();
  });

  it("shows the anonymised view: title, badge, the Kundenkarte, Umsatz, Verkäufe and Verlauf groups and no actions", async () => {
    serve("anonymised", true);
    await openPage(admin);

    expect(
      await screen.findByRole("heading", { level: 1, name: /^Anonymisierter Kunde Nr\. 7/ }),
    ).toBeTruthy();
    await waitFor(() => expect(document.title).toBe("Anonymisierter Kunde – KILIAN"));
    expect(screen.getByText("Anonymisiert")).toBeTruthy();

    expect(screen.queryByRole("heading", { level: 2, name: "Person" })).toBeNull();
    expect(screen.queryByRole("heading", { level: 2, name: "Adresse" })).toBeNull();
    expect(screen.queryByRole("heading", { level: 2, name: "Kontakt" })).toBeNull();
    expect(screen.getByRole("heading", { level: 2, name: "Kundenkarte" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Umsatz" })).toBeTruthy();

    expect(offeredActions()).toEqual([]);
  });

  it("shows no personal data and no card number on the anonymised view", async () => {
    serve("anonymised", true);
    await openPage(admin);
    await screen.findByRole("heading", { level: 1, name: /^Anonymisierter Kunde Nr\. 7/ });

    const page = text(document.body);
    for (const personal of [
      "Erika",
      "Muster",
      "Hauptstraße",
      "1010",
      "Wien",
      "erika@example.test",
      "234567",
    ])
      expect(page).not.toContain(personal);
    expect(page).not.toContain("2147391");
  });

  it("deactivates after confirmation with If-Match and sends isActive false", async () => {
    serve("active", true);
    await openPage(editor);
    mutationAnswer = () => json(200, customerFor("deactivated", true), { ETag: '"2"' });

    await userEvent.click(action("Deaktivieren")!);
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Deaktivieren" }));

    await waitFor(() => expect(calls("PUT", /\/active$/)).toHaveLength(1));
    const [, init] = calls("PUT", /\/active$/)[0]!;
    expect(ifMatch(init as RequestInit)).toBe('"1"');
    expect(bodyOf(init as RequestInit)).toEqual({ isActive: false });
  });

  it("asks 'Kunde löschen?' with the danger button and deletes with If-Match only after confirmation", async () => {
    serve("active", false);
    await openPage(editor);
    mutationAnswer = () => new Response(null, { status: 204 });

    await userEvent.click(action("Löschen")!);
    const dialog = await screen.findByRole("alertdialog", { name: "Kunde löschen?" });
    expect(text(dialog)).toContain("Die Kartennummer wird nicht wieder vergeben.");
    expect(calls("DELETE", new RegExp(ID))).toHaveLength(0);

    await userEvent.click(within(dialog).getByRole("button", { name: "Löschen" }));
    await waitFor(() =>
      expect(calls("DELETE", new RegExp(`/api/customers/${ID}$`))).toHaveLength(1),
    );
    const [, init] = calls("DELETE", new RegExp(`/api/customers/${ID}$`))[0]!;
    expect(ifMatch(init as RequestInit)).toBe('"1"');
  });

  it("asks 'Kunde anonymisieren?' with the irreversibility note and anonymises only after confirmation", async () => {
    serve("active", true);
    await openPage(admin);
    mutationAnswer = () => json(200, customerFor("anonymised", true), { ETag: '"2"' });

    await userEvent.click(action("Anonymisieren")!);
    const dialog = await screen.findByRole("alertdialog", { name: "Kunde anonymisieren?" });
    expect(text(dialog)).toContain(
      "Name, Adresse, E-Mail, Telefon und Kartennummer werden endgültig gelöscht",
    );
    expect(text(dialog)).toContain(
      "Die Verkäufe bleiben als „Anonymisierter Kunde Nr. 7“ erhalten.",
    );
    expect(text(dialog)).toContain("Das kann nicht rückgängig gemacht werden.");
    expect(calls("POST", /\/anonymise$/)).toHaveLength(0);

    await userEvent.click(within(dialog).getByRole("button", { name: "Anonymisieren" }));
    await waitFor(() => expect(calls("POST", /\/anonymise$/)).toHaveLength(1));
    const [, init] = calls("POST", /\/anonymise$/)[0]!;
    expect(ifMatch(init as RequestInit)).toBe('"1"');
    expect(
      await screen.findByRole("heading", { level: 1, name: /^Anonymisierter Kunde Nr\. 7/ }),
    ).toBeTruthy();
  });

  it("sends nothing when the anonymise confirmation is cancelled with Abbrechen or Escape", async () => {
    serve("active", true);
    await openPage(admin);

    await userEvent.click(action("Anonymisieren")!);
    const dialog = await screen.findByRole("alertdialog", { name: "Kunde anonymisieren?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Abbrechen" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());

    await userEvent.click(action("Anonymisieren")!);
    await screen.findByRole("alertdialog", { name: "Kunde anonymisieren?" });
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());

    expect(calls("POST", /\/anonymise$/)).toHaveLength(0);
  });

  it("replaces the card with a generated number when the field is left empty", async () => {
    serve("active", true);
    await openPage(admin);
    mutationAnswer = () => json(200, { ...current, cardNumber: NEW_CARD }, { ETag: '"2"' });

    await userEvent.click(action("Karte ersetzen")!);
    const dialog = await screen.findByRole("dialog", { name: /Karte ersetzen/ });
    await userEvent.click(within(dialog).getByRole("button", { name: "Karte ersetzen" }));

    await waitFor(() => expect(calls("PUT", /\/card$/)).toHaveLength(1));
    const [, init] = calls("PUT", /\/card$/)[0]!;
    expect(ifMatch(init as RequestInit)).toBe('"1"');
    expect(bodyOf(init as RequestInit).cardNumber ?? null).toBeNull();
  });

  it("replaces the card with a supplied number that is typed into the dialog", async () => {
    serve("active", true);
    await openPage(admin);
    mutationAnswer = () => json(200, { ...current, cardNumber: NEW_CARD }, { ETag: '"2"' });

    await userEvent.click(action("Karte ersetzen")!);
    const dialog = await screen.findByRole("dialog", { name: /Karte ersetzen/ });
    await userEvent.type(within(dialog).getByRole("textbox", { name: /Kartennummer/ }), NEW_CARD);
    await userEvent.click(within(dialog).getByRole("button", { name: "Karte ersetzen" }));

    await waitFor(() => expect(calls("PUT", /\/card$/)).toHaveLength(1));
    expect(bodyOf(calls("PUT", /\/card$/)[0]![1] as RequestInit).cardNumber).toBe(NEW_CARD);
  });

  it("keeps the replace dialog open and shows the taken-number text on 409 cardNumberTaken", async () => {
    serve("active", true);
    await openPage(admin);
    mutationAnswer = () =>
      json(
        409,
        { status: 409, code: "cardNumberTaken" },
        { "Content-Type": "application/problem+json" },
      );

    await userEvent.click(action("Karte ersetzen")!);
    const dialog = await screen.findByRole("dialog", { name: /Karte ersetzen/ });
    await userEvent.type(within(dialog).getByRole("textbox", { name: /Kartennummer/ }), NEW_CARD);
    await userEvent.click(within(dialog).getByRole("button", { name: "Karte ersetzen" }));

    expect(
      await within(dialog).findByText("Diese Kartennummer wurde bereits vergeben."),
    ).toBeTruthy();
    expect(screen.getByRole("dialog", { name: /Karte ersetzen/ })).toBeTruthy();
  });

  it("has no accessibility violations on the active details page for an Admin", async () => {
    serve("active", true);
    await openPage(admin);
    await screen.findByRole("heading", { level: 1, name: /^Muster Erika/ });

    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no accessibility violations on the deactivated details page", async () => {
    serve("deactivated", true);
    await openPage(admin);
    await screen.findByRole("heading", { level: 1, name: /^Muster Erika/ });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
