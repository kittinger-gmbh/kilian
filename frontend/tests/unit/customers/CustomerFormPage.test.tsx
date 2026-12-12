import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt } from "../detailsTestUtils";
import { chooseOption } from "../selectHelpers";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer form"; openapi `createCustomer`,
// `updateCustomer`, `findCustomerDuplicates`):
//   - `/kunden/neu` (permission `customers.edit`) renders the h1 "Neuer Kunde"; groups Person, Adresse, Kontakt, Kundenkarte.
//   - Rabattstufe is pre-set to the default level on create; "Keine Rabattstufe" sends an explicit null.
//   - Kartennummer (create only) with the camera button; hint "Leer lassen: Die Nummer wird beim Speichern vergeben.".
//   - Address fields are plain text (no suggestions, FR-036).
//   - Client errors at their field with the German texts; server codes (400 `errors` by field, 409 `code`) at their field.
//   - "Speichern" first runs `POST /api/customers/duplicates`; matches open the dialog "Möglicher Doppeleintrag".
//   - Toasts: "Kunde „{Name}“ gespeichert." and, for a generated number, "Kartennummer {Nummer} vergeben.".
//   - `/kunden/:id/bearbeiten`: 412 warns and shows the current values; a deactivated customer gets the note and no form.

const NEW = "/kunden/neu";
const EDIT = "/kunden/0195f6a0-0000-7000-8000-000000000001/bearbeiten";
const CUSTOMER_ID = "0195f6a0-0000-7000-8000-000000000001";
const GOLD = "00000000-0000-0000-0000-0000000000d1";
const SILBER = "00000000-0000-0000-0000-0000000000d2";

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

const levels = [
  { id: GOLD, name: "Gold", percent: 10, isDefault: true, customerCount: 0 },
  { id: SILBER, name: "Silber", percent: 5, isDefault: false, customerCount: 0 },
];

/** Appends the check digit to the first 12 digits of an EAN-13 (GS1, weights 1/3). */
function withCheckDigit(body: string): string {
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 ? 3 : 1),
    0,
  );
  return `${body}${(10 - (sum % 10)) % 10}`;
}
const VALID_CARD = withCheckDigit("214739112345");
const WRONG_CHECK_CARD = `214739112345${(Number(VALID_CARD.at(-1)) + 1) % 10}`;
const GROUPED_VALID_CARD = `2147391 12345 ${VALID_CARD.at(-1)}`;

/** A customer as the details endpoint returns it (`CustomerDetails`). */
function details(overrides: Record<string, unknown> = {}) {
  return {
    id: CUSTOMER_ID,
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
    cardNumber: VALID_CARD,
    discountLevel: { id: GOLD, name: "Gold", percent: 10 },
    revenue: 0,
    salesCount: 0,
    hasSales: false,
    created: { at: "2026-03-01T09:00:00Z", by: "Erika Muster" },
    changed: { at: "2026-03-01T09:00:00Z", by: "Erika Muster" },
    ...overrides,
  };
}

const fetchMock = vi.fn();

interface ServeOptions {
  customer?: ReturnType<typeof details>;
  levels?: typeof levels;
  duplicates?: { byName: unknown[]; byAddress: unknown[] };
  create?: () => Response;
  put?: () => Response;
}

/** Serves the levels, the customer (edit), the duplicate check and the save requests. */
function serve(options: ServeOptions = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const { pathname } = new URL(url, "http://localhost");
    if (pathname === "/api/discount-levels")
      return Promise.resolve(json(200, options.levels ?? levels));
    if (pathname === "/api/customers/duplicates")
      return Promise.resolve(json(200, options.duplicates ?? { byName: [], byAddress: [] }));
    if (pathname === "/api/customers" && method === "POST")
      return Promise.resolve(options.create?.() ?? json(201, details(), { ETag: '"1"' }));
    if (pathname === `/api/customers/${CUSTOMER_ID}` && method === "GET")
      return Promise.resolve(json(200, options.customer ?? details(), { ETag: '"1"' }));
    if (pathname === `/api/customers/${CUSTOMER_ID}` && method === "PUT")
      return Promise.resolve(options.put?.() ?? json(200, details(), { ETag: '"2"' }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const calls = (pathname: string, method: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      new URL(String(url), "http://localhost").pathname === pathname &&
      (init?.method ?? "GET") === method,
  );

/** The JSON body of the n-th (default: last) call to a path. */
function bodyOf(pathname: string, method: string, index = -1): Record<string, unknown> {
  const list = calls(pathname, method);
  const init = (list.at(index)?.[1] ?? {}) as RequestInit;
  return JSON.parse(String(init.body ?? "{}")) as Record<string, unknown>;
}

const field = (name: RegExp) => screen.getByRole("textbox", { name }) as HTMLInputElement;
const levelField = () => screen.getByRole("combobox", { name: /^Rabattstufe/ });
const saveButton = () => screen.getByRole("button", { name: "Speichern" });
const groupOf = (title: string) =>
  screen.getByRole("heading", { level: 2, name: title }).closest("section")!;

async function fillPerson() {
  await userEvent.type(field(/^Vorname/), "Erika");
  await userEvent.type(field(/^Nachname/), "Muster");
}

async function fillAddress() {
  await userEvent.type(field(/^Straße/), "Hauptstraße");
  await userEvent.type(field(/^Hausnummer/), "12");
  await userEvent.type(field(/^PLZ/), "1010");
  await userEvent.type(field(/^Ort/), "Wien");
}

describe("Customer form (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, "mediaDevices");
  });

  describe("discount level and card number", () => {
    it("pre-selects the default level on create and sends it", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();

      await userEvent.click(saveButton());

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
      expect(bodyOf("/api/customers", "POST")).toMatchObject({ discountLevelId: GOLD });
    });

    it("pre-selects no level when there is no default", async () => {
      serve({ levels: levels.map((level) => ({ ...level, isDefault: false })) });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();

      await userEvent.click(saveButton());

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
      expect(bodyOf("/api/customers", "POST").discountLevelId ?? null).toBeNull();
    });

    it("sends the chosen level as its id", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();

      await chooseOption(levelField(), "Silber (5 %)");
      await userEvent.click(saveButton());

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
      expect(bodyOf("/api/customers", "POST")).toMatchObject({ discountLevelId: SILBER });
    });

    it("sends null for 'Keine Rabattstufe' (an explicit null means none on the server)", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();

      await chooseOption(levelField(), "Keine Rabattstufe");
      await userEvent.click(saveButton());

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
      expect(bodyOf("/api/customers", "POST")).toHaveProperty("discountLevelId", null);
    });

    it("shows the hint for the empty card number field", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });

      expect(
        screen.getByText("Leer lassen: Die Nummer wird beim Speichern vergeben."),
      ).toBeTruthy();
    });

    it("shows the camera button on the card number field when a camera exists", async () => {
      Object.defineProperty(window, "isSecureContext", { configurable: true, value: true });
      Object.defineProperty(navigator, "mediaDevices", {
        configurable: true,
        value: {
          getUserMedia: vi.fn(async () => ({ getTracks: () => [], getVideoTracks: () => [] })),
          enumerateDevices: vi.fn(async () => [{ kind: "videoinput" }]),
        },
      });
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });

      const camera = await within(groupOf("Kundenkarte")).findByRole("button", {
        name: "Mit Kamera scannen",
      });
      expect(
        field(/^Kartennummer/).compareDocumentPosition(camera) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
    });

    it("keeps the address fields plain text: no suggestions and no lookup request", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });

      const street = field(/^Straße/);
      await userEvent.type(street, "Haupt");

      expect(street.getAttribute("role")).toBeNull();
      expect(street.getAttribute("aria-autocomplete")).toBeNull();
      expect(screen.queryByRole("listbox")).toBeNull();
      expect(fetchMock.mock.calls.every(([url]) => String(url).startsWith("/api/"))).toBe(true);
    });
  });

  describe("client errors", () => {
    it.each([
      [
        "card number with a wrong check digit",
        /^Kartennummer/,
        WRONG_CHECK_CARD,
        "Ungültige Prüfziffer.",
      ],
      [
        "card number outside the customer range",
        /^Kartennummer/,
        "4006381333931",
        "Die Nummer liegt nicht im Kundenkartenbereich (2147391…).",
      ],
      [
        "email without a domain",
        /^E-Mail/,
        "muster@",
        "Bitte eine gültige E-Mail-Adresse eingeben.",
      ],
      ["phone with letters", /^Telefon/, "abc", "Nur Ziffern, Leerzeichen und + / - ( ) erlaubt."],
      [
        "PLZ with a leading zero",
        /^PLZ/,
        "0123",
        "Die PLZ besteht aus vier Ziffern und beginnt nicht mit 0.",
      ],
    ])(
      "shows the German text for a %s at its field and does not save",
      async (_, name, value, message) => {
        serve();
        renderAt(NEW, editor);
        await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
        await fillPerson();
        await userEvent.type(field(name), value);

        await userEvent.click(saveButton());

        expect(await screen.findByText(message)).toBeTruthy();
        expect(field(name).getAttribute("aria-invalid")).toBe("true");
        expect(calls("/api/customers", "POST")).toHaveLength(0);
      },
    );

    it("accepts a card number typed with spaces that is in the customer range", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await userEvent.type(field(/^Kartennummer/), GROUPED_VALID_CARD);

      await userEvent.click(saveButton());

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
      expect(bodyOf("/api/customers", "POST")).toMatchObject({ cardNumber: GROUPED_VALID_CARD });
    });
  });

  describe("server errors", () => {
    it("maps a 400 field error for the PLZ and the email to their fields", async () => {
      serve({
        create: () =>
          json(400, {
            status: 400,
            traceId: "t",
            errors: { plz: ["invalidFormat"], email: ["invalidFormat"] },
          }),
      });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await userEvent.type(field(/^E-Mail/), "muster@example.test");

      await userEvent.click(saveButton());

      expect(
        await screen.findByText("Die PLZ besteht aus vier Ziffern und beginnt nicht mit 0."),
      ).toBeTruthy();
      expect(screen.getByText("Bitte eine gültige E-Mail-Adresse eingeben.")).toBeTruthy();
    });

    it("maps a 400 invalid check digit of the supplied card number to the card field", async () => {
      serve({
        create: () =>
          json(400, { status: 400, traceId: "t", errors: { cardNumber: ["invalidCheckDigit"] } }),
      });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await userEvent.type(field(/^Kartennummer/), GROUPED_VALID_CARD);

      await userEvent.click(saveButton());

      expect(await screen.findByText("Ungültige Prüfziffer.")).toBeTruthy();
      expect(field(/^Kartennummer/).getAttribute("aria-invalid")).toBe("true");
    });

    it("maps a 409 cardNumberTaken to the card field with the one text for issued numbers", async () => {
      serve({
        create: () => json(409, { status: 409, code: "cardNumberTaken" }),
      });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await userEvent.type(field(/^Kartennummer/), GROUPED_VALID_CARD);

      await userEvent.click(saveButton());

      expect(await screen.findByText("Diese Kartennummer wurde bereits vergeben.")).toBeTruthy();
      expect(field(/^Kartennummer/).getAttribute("aria-invalid")).toBe("true");
    });
  });

  describe("duplicate check and saving", () => {
    const match = {
      id: "0195f6a0-0000-7000-8000-000000000009",
      displayName: "Muster Erika",
      plz: "1010",
      place: "Wien",
      street: "Hauptstraße",
      houseNumber: "12",
    };

    it("checks for duplicates on Speichern, sends the address, and saves nothing on Abbrechen", async () => {
      serve({ duplicates: { byName: [match], byAddress: [] } });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await fillAddress();

      await userEvent.click(saveButton());

      expect(await screen.findByRole("dialog", { name: "Möglicher Doppeleintrag" })).toBeTruthy();
      expect(bodyOf("/api/customers/duplicates", "POST")).toMatchObject({
        firstName: "Erika",
        lastName: "Muster",
        plz: "1010",
      });
      expect(calls("/api/customers", "POST")).toHaveLength(0);

      await userEvent.click(
        within(screen.getByRole("dialog", { name: "Möglicher Doppeleintrag" })).getByRole(
          "button",
          {
            name: "Abbrechen",
          },
        ),
      );

      await waitFor(() =>
        expect(screen.queryByRole("dialog", { name: "Möglicher Doppeleintrag" })).toBeNull(),
      );
      expect(calls("/api/customers", "POST")).toHaveLength(0);
    });

    it("saves after 'Trotzdem speichern' in the duplicate dialog", async () => {
      serve({ duplicates: { byName: [match], byAddress: [] } });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await fillAddress();
      await userEvent.click(saveButton());
      const dialog = await screen.findByRole("dialog", { name: "Möglicher Doppeleintrag" });

      await userEvent.click(within(dialog).getByRole("button", { name: "Trotzdem speichern" }));

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
    });

    it("saves straight away without a dialog when there are no duplicates", async () => {
      serve();
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();

      await userEvent.click(saveButton());

      await waitFor(() => expect(calls("/api/customers", "POST")).toHaveLength(1));
      expect(screen.queryByRole("dialog", { name: "Möglicher Doppeleintrag" })).toBeNull();
    });

    it("toasts the saved customer name", async () => {
      serve({ create: () => json(201, details(), { ETag: '"1"' }) });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();
      await userEvent.type(field(/^Kartennummer/), GROUPED_VALID_CARD);

      await userEvent.click(saveButton());

      expect(await screen.findByText("Kunde „Muster Erika“ gespeichert.")).toBeTruthy();
      expect(screen.queryByText(/vergeben\.$/)).toBeNull();
    });

    it("names a generated card number in the toast", async () => {
      serve({
        create: () => json(201, details({ cardNumber: VALID_CARD }), { ETag: '"1"' }),
      });
      renderAt(NEW, editor);
      await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
      await fillPerson();

      await userEvent.click(saveButton());

      // The message is one plain string (router state must stay cloneable): the saved text, then the number.
      expect(
        await screen.findByText(
          `Kunde „Muster Erika“ gespeichert. Kartennummer 2147391 12345 ${VALID_CARD.at(-1)} vergeben.`,
        ),
      ).toBeTruthy();
      expect(bodyOf("/api/customers", "POST").cardNumber ?? null).toBeNull();
    });
  });

  describe("edit", () => {
    it("on 412 warns, shows the current values and saves again with the new ETag", async () => {
      serve();
      renderAt(EDIT, editor);
      await waitFor(() => expect(field(/^Vorname/).value).toBe("Erika"));

      // Another editor changes the customer after it was loaded here.
      const fresh = details({ firstName: "Erika Maria", displayName: "Muster Erika Maria" });
      fetchMock.mockImplementation((url: string, init?: RequestInit) => {
        if ((init?.method ?? "GET") === "PUT")
          return Promise.resolve(json(412, { status: 412, traceId: "x" }));
        if ((init?.method ?? "GET") === "GET" && String(url).endsWith(CUSTOMER_ID))
          return Promise.resolve(json(200, fresh, { ETag: '"2"' }));
        if (String(url).endsWith("/api/customers/duplicates"))
          return Promise.resolve(json(200, { byName: [], byAddress: [] }));
        return Promise.resolve(json(200, levels));
      });

      await userEvent.clear(field(/^Vorname/));
      await userEvent.type(field(/^Vorname/), "Erika Mia");
      await userEvent.click(saveButton());

      expect(
        await screen.findByText(
          "Der Kunde wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
        ),
      ).toBeTruthy();
      await waitFor(() => expect(field(/^Vorname/).value).toBe("Erika Maria"));
    });

    it("shows the note and no form for a deactivated customer", async () => {
      serve({ customer: details({ status: "deactivated" }) });
      renderAt(EDIT, editor);

      expect(
        await screen.findByText("Deaktivierte Kunden können nicht bearbeitet werden."),
      ).toBeTruthy();
      expect(
        screen
          .getAllByRole("link")
          .some((link) => link.getAttribute("href") === `/kunden/${CUSTOMER_ID}`),
      ).toBe(true);
      expect(screen.queryByRole("button", { name: "Speichern" })).toBeNull();
      expect(screen.queryByRole("textbox", { name: /^Vorname/ })).toBeNull();
    });
  });

  it("has no accessibility violations on the create form", async () => {
    serve();
    renderAt(NEW, editor);
    await screen.findByRole("heading", { level: 1, name: "Neuer Kunde" });
    await field(/^Vorname/);

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
