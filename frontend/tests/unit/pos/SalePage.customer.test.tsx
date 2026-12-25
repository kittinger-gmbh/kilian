// Red until T081 (frontend/src/sections/pos/SalePage.tsx): the customer bar, "Kunde suchen" and the customer texts are not
// there yet. Contract: specs/015-customer-management/contracts/ui-routes.md "Kassa", design-guidelines 3p, spec US2-1 to
// US2-8 and FR-028, FR-031. Lookup answers and the customer endpoints come from customerTestUtils.tsx.
import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import {
  CARD_ERIKA,
  CARD_INACTIVE,
  CARD_UNKNOWN,
  ERIKA,
  MAX,
  SEARCH_ELIGIBILITY_PAGE,
  postsTo,
  problem,
  serveTill,
} from "./customerTestUtils";
import {
  EAN_KERZE,
  EAN_UNBEKANNT,
  REGISTER_ID,
  eur,
  json,
  renderRoutes,
  setLayout,
} from "./posTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";
const SEARCH_FIELD = "Name, Adresse, E-Mail, Telefon oder Kartennummer";
const SALES_PATH = `/api/pos/registers/${REGISTER_ID}/sales`;

// The pages sit inside the shell's <main>, as in the app.
const saleRoutes = [
  {
    path: "/kassa/:id",
    element: (
      <main>
        <SalePage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
  { path: "/kassa/:id/tagesabschluss", element: <main>Tagesabschluss</main> },
];

type TillOptions = Parameters<typeof serveTill>[0];

function openTill(options: TillOptions = {}) {
  setLayout(true);
  const fetchMock = serveTill(options);
  const router = renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`);
  return { router, fetchMock };
}

const scanField = () => screen.getByRole("textbox", { name: SCAN_LABEL });
const basketLines = () => screen.queryAllByTestId("basket-line");
const pay = () => screen.getByRole("button", { name: "Bezahlen" });

/** Types a scan (or text) and presses Enter, as the scanner does. */
async function scan(user: ReturnType<typeof userEvent.setup>, input: string) {
  await user.type(scanField(), `${input}{Enter}`);
}

async function ready() {
  return screen.findByRole("textbox", { name: SCAN_LABEL });
}

/** Links Erika by her card and waits for the customer bar. */
async function linkErika(user: ReturnType<typeof userEvent.setup>) {
  await scan(user, CARD_ERIKA);
  await screen.findByText("Erika Muster");
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("linking a customer by card", () => {
  it("shows name and level of a valid card and adds no article", async () => {
    const user = userEvent.setup();
    const { fetchMock } = openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);

    expect(screen.getByText("Stammkunde · 10 %")).toBeTruthy();
    expect(basketLines()).toHaveLength(0);
    expect(postsTo(fetchMock, "/api/customers/card-lookup")).toEqual([{ cardNumber: CARD_ERIKA }]);
  });

  it("names a number that belongs to no customer and leaves the sale unchanged", async () => {
    const user = userEvent.setup();
    openTill();
    await ready();
    await scan(user, CARD_UNKNOWN);

    expect(await screen.findByText(`Unbekannte Kundenkarte ${CARD_UNKNOWN}.`)).toBeTruthy();
    expect(screen.queryByText("Stammkunde · 10 %")).toBeNull();
    expect(basketLines()).toHaveLength(0);
  });

  it("names a deactivated customer in the status bar and links nothing", async () => {
    const user = userEvent.setup();
    openTill({
      card: () => problem(409, "customerInactive", { displayName: "Erika Muster" }),
    });
    await ready();
    await scan(user, CARD_INACTIVE);

    expect(await screen.findByText("Kunde „Erika Muster“ ist deaktiviert.")).toBeTruthy();
    expect(screen.queryByText("Stammkunde · 10 %")).toBeNull();
  });

  it("offers Kunde suchen next to the scan field, as a primary target, and links the pick", async () => {
    const user = userEvent.setup();
    openTill({ search: () => json(200, [MAX]) });
    await ready();

    const button = screen.getByRole("button", { name: "Kunde suchen" });
    expect(button.getAttribute("data-touch")).toBe("primary");
    await user.click(button);

    const dialog = await screen.findByRole("dialog", { name: "Kunde suchen" });
    await user.type(within(dialog).getByLabelText(SEARCH_FIELD), "Beispiel");
    await user.click(await within(dialog).findByRole("button", { name: /Max Beispiel/ }));

    expect(await screen.findByText("Max Beispiel")).toBeTruthy();
    expect(screen.getByText("Vielkunde · 15 %")).toBeTruthy();
    expect(screen.queryByRole("dialog", { name: "Kunde suchen" })).toBeNull();
  });
});

describe("line discounts of the linked customer", () => {
  it("gives an eligible line the customer default: 10 % Kundenrabatt and the reduced amount", async () => {
    const user = userEvent.setup();
    openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);
    await scan(user, EAN_KERZE);

    const line = (await screen.findAllByTestId("basket-line"))[0]!;
    expect(within(line).getByText("10 % Kundenrabatt")).toBeTruthy();
    expect(line.textContent).toContain(eur(8.91));
  });

  it("shows kein Kundenrabatt on a line that is excluded from the customer discount", async () => {
    const user = userEvent.setup();
    openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);
    await scan(user, EAN_UNBEKANNT);

    const line = (await screen.findAllByTestId("basket-line"))[0]!;
    expect(within(line).getByText("kein Kundenrabatt")).toBeTruthy();
    expect(within(line).queryByText(/% Kundenrabatt/)).toBeNull();
  });

  it("gives no default and no texts while no customer is linked", async () => {
    const user = userEvent.setup();
    openTill();
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");

    expect(screen.queryByText(/Kundenrabatt/)).toBeNull();
    expect(screen.queryByText(/davon Kundenrabatt/)).toBeNull();
  });

  it("shows davon Kundenrabatt with the sum of the customer defaults in the totals", async () => {
    const user = userEvent.setup();
    openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);
    await scan(user, EAN_KERZE);

    const label = await screen.findByText(/davon Kundenrabatt/);
    expect(label.parentElement?.textContent).toContain(eur(0.99));
  });

  it("sends the customer snapshot and the default line discount with the sale", async () => {
    const user = userEvent.setup();
    const { fetchMock } = openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);
    await scan(user, EAN_KERZE);
    await screen.findByText("10 % Kundenrabatt");

    await user.click(pay());
    await user.click(await screen.findByRole("button", { name: "Verkauf abschließen" }));

    await waitFor(() => expect(postsTo(fetchMock, SALES_PATH)).toHaveLength(1));
    const body = postsTo(fetchMock, SALES_PATH)[0] as {
      customer: { id: string; discountPercent: number; discountLevelName: string };
      lines: { lineDiscountSource: string; lineDiscountPercent: number }[];
    };
    expect(body.customer).toEqual(
      expect.objectContaining({
        id: ERIKA.id,
        discountPercent: 10,
        discountLevelName: "Stammkunde",
      }),
    );
    expect(body.lines[0]).toEqual(
      expect.objectContaining({ lineDiscountSource: "customer", lineDiscountPercent: 10 }),
    );
  });
});

describe("articles picked in the advanced search with a linked customer", () => {
  /** Opens Erweiterte Suche, searches and picks the article of the given name. */
  async function pickFromAdvancedSearch(user: ReturnType<typeof userEvent.setup>, name: string) {
    await user.click(screen.getByRole("button", { name: "Erweiterte Suche" }));
    const dialog = await screen.findByRole("dialog", { name: "Artikel suchen" });
    await user.click(within(dialog).getByRole("button", { name: "Suchen" }));
    await within(dialog).findByText("2 Artikel gefunden");
    const row = within(dialog).getByRole("row", { name: new RegExp(name) });
    await user.click(within(row).getByRole("button", { name: "Auswählen" }));
    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: "Artikel suchen" })).toBeNull(),
    );
  }

  it("gives an article of a category marked kein Kundenrabatt no customer discount", async () => {
    const user = userEvent.setup();
    openTill({
      card: () => json(200, ERIKA),
      articleSearch: () => json(200, SEARCH_ELIGIBILITY_PAGE),
    });
    await ready();
    await linkErika(user);
    await pickFromAdvancedSearch(user, "Duftkerze");

    const line = (await screen.findAllByTestId("basket-line"))[0]!;
    expect(within(line).getByText("kein Kundenrabatt")).toBeTruthy();
    expect(within(line).queryByText(/% Kundenrabatt/)).toBeNull();
  });

  it("gives an eligible article picked in the advanced search the customer discount", async () => {
    const user = userEvent.setup();
    openTill({
      card: () => json(200, ERIKA),
      articleSearch: () => json(200, SEARCH_ELIGIBILITY_PAGE),
    });
    await ready();
    await linkErika(user);
    await pickFromAdvancedSearch(user, "Stumpenkerze rot");

    const line = (await screen.findAllByTestId("basket-line"))[0]!;
    expect(within(line).getByText("10 % Kundenrabatt")).toBeTruthy();
    expect(within(line).queryByText("kein Kundenrabatt")).toBeNull();
  });
});

describe("finalizing with a customer who is no longer active", () => {
  it("refuses the sale with the name and offers Kunde entfernen, which removes the customer", async () => {
    const user = userEvent.setup();
    openTill({
      card: () => json(200, ERIKA),
      sale: () => problem(409, "customerInactive"),
    });
    await ready();
    await linkErika(user);
    await scan(user, EAN_KERZE);
    await screen.findByText("10 % Kundenrabatt");

    await user.click(pay());
    await user.click(await screen.findByRole("button", { name: "Verkauf abschließen" }));

    expect(
      await screen.findByText(
        "Kunde „Erika Muster“ ist nicht mehr aktiv. Bitte den Kunden entfernen.",
      ),
    ).toBeTruthy();
    await user.click(screen.getByRole("button", { name: "Kunde entfernen" }));

    await waitFor(() => expect(screen.queryByText("Erika Muster")).toBeNull());
    expect(screen.queryByText(/Kundenrabatt/)).toBeNull();
    expect(screen.getByRole("button", { name: "Kunde suchen" })).toBeTruthy();
  });
});

describe("leave guard with a customer linked", () => {
  it("still asks before leaving the page with lines in the basket", async () => {
    const user = userEvent.setup();
    const { router } = openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");

    await act(() => router.navigate("/kassa"));
    expect(await screen.findByRole("alertdialog", { name: "Verkauf verwerfen?" })).toBeTruthy();
  });
});

describe("accessibility", () => {
  it("has no axe violations with a linked customer and a line in the basket", async () => {
    const user = userEvent.setup();
    openTill({ card: () => json(200, ERIKA) });
    await ready();
    await linkErika(user);
    await scan(user, EAN_KERZE);
    await screen.findByText("10 % Kundenrabatt");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
