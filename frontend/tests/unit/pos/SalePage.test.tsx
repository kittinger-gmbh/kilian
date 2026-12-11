// Red until T074 (frontend/src/sections/pos/SalePage.tsx): the page is a stub that renders nothing.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Sales screen", design-guidelines section 3p "Kassa".
// Hooks used here are listed in posTestUtils.tsx (data-layout, data-testid="basket-line").
import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import {
  AUSLAUF,
  EAN_AUSLAUF,
  EAN_KERZE,
  EAN_UNBEKANNT,
  REGISTER_ID,
  eur,
  renderRoutes,
  servePos,
  setLayout,
} from "./posTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";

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

function openSale(wide = false) {
  setLayout(wide);
  servePos();
  const router = renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`);
  return router;
}

describe("register header", () => {
  it("names the register in the title and links Kasse wechseln to the selection", async () => {
    const router = openSale();
    await ready();
    expect(screen.getByRole("heading", { level: 1 }).textContent).toContain("Kasse 1");
    await userEvent.click(screen.getByRole("link", { name: "Kasse wechseln" }));
    expect(router.state.location.pathname).toBe("/kassa");
    expect(router.state.location.state).toEqual({ chooseRegister: true });
  });
});

const scanField = () => screen.getByRole("textbox", { name: SCAN_LABEL });
const basketLines = () => screen.queryAllByTestId("basket-line");
const liveText = () =>
  Array.from(document.querySelectorAll("[aria-live]"))
    .map((element) => element.textContent)
    .join(" ");
const alertText = () => screen.getByRole("alert").textContent ?? "";
const pay = () => screen.getByRole("button", { name: "Bezahlen" });

/** Types a scan (or text) and presses Enter, as the scanner does. */
async function scan(user: ReturnType<typeof userEvent.setup>, input: string) {
  await user.type(scanField(), `${input}{Enter}`);
}

async function ready() {
  return screen.findByRole("textbox", { name: SCAN_LABEL });
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("sales screen layout", () => {
  it("places the basket beside the actions from 1024 px", async () => {
    openSale(true);
    await ready();
    expect(document.querySelector("[data-layout]")?.getAttribute("data-layout")).toBe("split");
  });

  it("stacks the basket and the actions below 1024 px", async () => {
    openSale(false);
    await ready();
    expect(document.querySelector("[data-layout]")?.getAttribute("data-layout")).toBe("stacked");
  });
});

describe("scan field and messages", () => {
  it("labels the scan field and focuses it on open", async () => {
    openSale();
    await ready();
    expect(document.activeElement).toBe(scanField());
  });

  it("adds a scanned article and announces it in the live region", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_KERZE);

    expect(await screen.findByText("Stumpenkerze rot")).toBeTruthy();
    expect(basketLines()).toHaveLength(1);
    await waitFor(() => expect(liveText()).toContain("Stumpenkerze rot hinzugefügt, Anzahl 1."));
    expect(document.activeElement).toBe(scanField());
  });

  it("raises the line of a second scan of the same article to 2", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_KERZE);
    await scan(user, EAN_KERZE);

    await waitFor(() => expect(liveText()).toContain("Anzahl 2."));
    expect(basketLines()).toHaveLength(1);
  });

  it("shows a deactivated article in the status bar and adds nothing", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_AUSLAUF);

    await waitFor(() =>
      expect(alertText()).toContain(
        `${AUSLAUF.name} ist deaktiviert und kann nicht verkauft werden.`,
      ),
    );
    expect(basketLines()).toHaveLength(0);
  });

  it("shows an unknown EAN with the action Erweiterte Suche and adds nothing", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_UNBEKANNT);

    await waitFor(() =>
      expect(alertText()).toContain(`Kein Artikel mit der EAN ${EAN_UNBEKANNT}.`),
    );
    expect(
      within(screen.getByRole("alert")).getByRole("button", { name: "Erweiterte Suche" }),
    ).toBeTruthy();
    expect(basketLines()).toHaveLength(0);
  });
});

describe("search dialog", () => {
  it("opens the search prefilled with a text scan and adds nothing before a pick", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, "Duftkerze");

    const dialog = await screen.findByRole("dialog", { name: "Artikel suchen" });
    expect(within(dialog).getByRole("textbox", { name: "Name enthält" })).toHaveProperty(
      "value",
      "Duftkerze",
    );
    expect(basketLines()).toHaveLength(0);
  });

  it("Erweiterte Suche picks an active article and disables the deactivated rows", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await user.click(screen.getByRole("button", { name: "Erweiterte Suche" }));

    const dialog = await screen.findByRole("dialog", { name: "Artikel suchen" });
    await user.click(within(dialog).getByRole("button", { name: "Suchen" }));
    await within(dialog).findByText("2 Artikel gefunden");

    const deactivated = within(dialog).getByRole("row", { name: /Restposten Kerze/ });
    expect(within(deactivated).getByText("Deaktiviert")).toBeTruthy();
    expect(within(deactivated).getByRole("button", { name: "Auswählen" })).toHaveProperty(
      "disabled",
      true,
    );

    const active = within(dialog).getByRole("row", { name: /Stumpenkerze rot/ });
    await user.click(within(active).getByRole("button", { name: "Auswählen" }));
    await waitFor(() => expect(basketLines()).toHaveLength(1));
    expect(screen.getByText("Stumpenkerze rot")).toBeTruthy();
  });
});

describe("totals and actions", () => {
  it("groups Bezahlen with Verkauf verwerfen, and Einlage and Entnahme with Rabatt auf Verkauf (issue #118)", async () => {
    openSale();
    await ready();
    const payGroup = pay().parentElement;
    expect(screen.getByRole("button", { name: "Verkauf verwerfen" }).parentElement).toBe(payGroup);
    const discountGroup = screen.getByRole("button", { name: "Rabatt auf Verkauf" }).parentElement;
    expect(discountGroup).not.toBe(payGroup);
    expect(screen.getByRole("button", { name: "Einlage" }).parentElement).toBe(discountGroup);
    expect(screen.getByRole("button", { name: "Entnahme" }).parentElement).toBe(discountGroup);
  });

  it("enables Bezahlen only with at least one line", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    expect(pay().hasAttribute("disabled")).toBe(true);
    await scan(user, EAN_KERZE);
    await waitFor(() => expect(pay().hasAttribute("disabled")).toBe(false));
  });

  it("empties the basket with Verkauf verwerfen after a confirmation, sending nothing", async () => {
    const user = userEvent.setup();
    const fetchMock = servePos();
    setLayout(false);
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`);
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");

    await user.click(screen.getByRole("button", { name: "Verkauf verwerfen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Verkauf verwerfen?" });
    await user.click(within(dialog).getByRole("button", { name: "Verwerfen" }));

    await waitFor(() => expect(basketLines()).toHaveLength(0));
    expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "POST")).toEqual([]);
  });
});

describe("line discount", () => {
  it("shows the message for a discount above the line amount and keeps the dialog open", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");

    await user.click(screen.getByRole("button", { name: /^Rabatt Stumpenkerze rot/ }));
    const dialog = await screen.findByRole("dialog", { name: "Rabatt auf Position" });
    await user.click(within(dialog).getByRole("button", { name: /^€ / }));
    const pad = await screen.findByRole("dialog", { name: "Betrag" });
    for (const key of ["5", "0"]) {
      await user.click(within(pad).getByRole("button", { name: key }));
    }
    await user.click(within(pad).getByRole("button", { name: "OK" }));

    expect(within(dialog).getByRole("alert").textContent).toBe(
      "Der Rabatt darf den Betrag der Position nicht übersteigen.",
    );
    expect(
      (within(dialog).getByRole("button", { name: "Übernehmen" }) as HTMLButtonElement).disabled,
    ).toBe(true);
    expect(screen.getByRole("dialog", { name: "Rabatt auf Position" })).toBeTruthy();
    expect(document.body.textContent).not.toContain("−50");
  });

  it("applies an amount discount to the line", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");

    await user.click(screen.getByRole("button", { name: /^Rabatt Stumpenkerze rot/ }));
    const dialog = await screen.findByRole("dialog", { name: "Rabatt auf Position" });
    await user.click(within(dialog).getByRole("button", { name: /^€ / }));
    const pad = await screen.findByRole("dialog", { name: "Betrag" });
    for (const key of ["2", ",", "5"]) {
      await user.click(within(pad).getByRole("button", { name: key }));
    }
    await user.click(within(pad).getByRole("button", { name: "OK" }));
    await user.click(within(dialog).getByRole("button", { name: "Übernehmen" }));

    const line = (await screen.findAllByTestId("basket-line"))[0]!;
    expect(line.textContent).toContain(eur(7.4));
    expect(line.textContent).toContain("−2,50");
  });
});

describe("leave guard", () => {
  it("asks before leaving the page with lines in the basket and stays when Abbrechen is pressed", async () => {
    const user = userEvent.setup();
    const router = openSale();
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");

    await act(() => router.navigate("/kassa"));
    const dialog = await screen.findByRole("alertdialog", { name: "Verkauf verwerfen?" });
    expect(
      within(dialog).getByText("Der aktuelle Verkauf mit 1 Position wird verworfen."),
    ).toBeTruthy();
    await user.click(within(dialog).getByRole("button", { name: "Abbrechen" }));
    expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_ID}`);

    await act(() => router.navigate("/kassa"));
    await user.click(
      within(await screen.findByRole("alertdialog", { name: "Verkauf verwerfen?" })).getByRole(
        "button",
        {
          name: "Verwerfen",
        },
      ),
    );
    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
  });

  it("warns the browser before a reload while lines exist, and not with an empty basket", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();

    const empty = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(empty);
    expect(empty.defaultPrevented).toBe(false);

    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");
    const withLines = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(withLines);
    expect(withLines.defaultPrevented).toBe(true);
  });
});

describe("accessibility", () => {
  it("has no axe violations with a line in the basket", async () => {
    const user = userEvent.setup();
    openSale(true);
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

/** Reports `(pointer: coarse)` as `coarse` on top of the layout mock of `setLayout`. */
function setPointer(coarse: boolean) {
  setLayout(false);
  const layout = window.matchMedia;
  window.matchMedia = ((query: string) => ({
    ...layout(query),
    matches: query === "(pointer: coarse)" ? coarse : layout(query).matches,
  })) as unknown as typeof window.matchMedia;
}

describe("touch targets", () => {
  it("marks the scan field, Bezahlen, Rabatt auf Verkauf and the line controls as primary (56 px, FR-045)", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    expect(scanField().getAttribute("data-touch")).toBe("primary");

    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");
    expect(pay().getAttribute("data-touch")).toBe("primary");
    expect(
      screen.getByRole("button", { name: "Rabatt auf Verkauf" }).getAttribute("data-touch"),
    ).toBe("primary");

    // Every control of the basket line except the remove button (it carries a title, the others do not).
    const controls = within(basketLines()[0]!)
      .getAllByRole("button")
      .filter((button) => button.getAttribute("title") === null);
    expect(controls).toHaveLength(4);
    for (const control of controls) {
      expect(control.getAttribute("data-touch"), control.getAttribute("aria-label") ?? "").toBe(
        "primary",
      );
    }
  });

  it("leaves the remove button of a line at 44 px (not primary)", async () => {
    const user = userEvent.setup();
    openSale();
    await ready();
    await scan(user, EAN_KERZE);
    await screen.findByText("Stumpenkerze rot");
    const remove = within(basketLines()[0]!).getByRole("button", { name: /entfernen/ });
    expect(remove.hasAttribute("data-touch")).toBe(false);
  });
});

describe("scan field input mode", () => {
  it("suppresses the on-screen keyboard on a coarse pointer, and the Tastatur toggle brings it back", async () => {
    const user = userEvent.setup();
    setPointer(true);
    servePos();
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`);
    await ready();
    expect(scanField().getAttribute("inputmode")).toBe("none");

    await user.click(screen.getByRole("button", { name: "Tastatur" }));
    expect(scanField().getAttribute("inputmode")).toBe("text");
  });

  it("keeps the normal text keyboard on a fine pointer", async () => {
    setPointer(false);
    servePos();
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`);
    await ready();
    expect(scanField().getAttribute("inputmode")).toBe("text");
    expect(screen.queryByRole("button", { name: "Tastatur" })).toBeNull();
  });
});
