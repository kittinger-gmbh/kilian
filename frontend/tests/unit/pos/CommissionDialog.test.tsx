// Contract: specs/017-kommissionsware/contracts/ui-routes.md "Kassa" (tiles, article list, texts, focus, scan pause),
// spec US2 and FR-021 to FR-026. The dialog is tested alone; button, focus return and basket through `SalePage`.
import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CommissionDialog } from "../../../src/sections/pos/CommissionDialog";
import { SalePage } from "../../../src/sections/pos/SalePage";
import {
  EAN_KERZE,
  REGISTER_ID,
  eur,
  json,
  renderRoutes,
  renderWithAuth,
  servePos,
  setLayout,
} from "./posTestUtils";

const GROUPS = [
  {
    id: "00000000-0000-0000-0000-00000000f001",
    name: "Karten",
    articles: [
      {
        id: "0195f6a0-0000-7000-8000-00000000f101",
        name: "Karten 3,50 €",
        sellingPrice: 3.5,
        customerDiscountEligible: true,
      },
      {
        id: "0195f6a0-0000-7000-8000-00000000f102",
        name: "Karten, freier Preis",
        sellingPrice: null,
        customerDiscountEligible: true,
      },
    ],
  },
  {
    id: "00000000-0000-0000-0000-00000000f002",
    name: "Keramik",
    articles: [
      {
        id: "0195f6a0-0000-7000-8000-00000000f201",
        name: "Schale",
        sellingPrice: 12,
        customerDiscountEligible: false,
      },
    ],
  },
];

const PATH = "/api/pos/commission-articles";
const EMPTY = "Es ist noch keine Kommissionsware eingerichtet.";
const addName = (name: string) => `„${name}“ hinzufügen`;

/** The point-of-sale fake plus the commission list; `answer` replaces the list. */
function serve(answer: () => Response | Promise<Response> = () => json(200, GROUPS)) {
  setLayout(false);
  const base = servePos();
  const fetchMock = vi.fn((url: string, init?: RequestInit) =>
    new URL(url, "http://localhost").pathname === PATH
      ? Promise.resolve(answer())
      : base(url, init),
  );
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

function renderDialog() {
  const onPick = vi.fn();
  const onClose = vi.fn();
  renderWithAuth(<CommissionDialog open onPick={onPick} onClose={onClose} />);
  return { onPick, onClose };
}

const tile = (name: string) =>
  screen.findByRole("button", { name: new RegExp(`^${name}\\s*\\d+ Artikel$`) });

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("CommissionDialog tiles", () => {
  it("shows one tile per subcategory with name and article count, in the order of the answer", async () => {
    serve();
    renderDialog();
    const dialog = screen.getByRole("dialog", { name: "Kommissionsware" });
    expect((await tile("Karten")).textContent).toContain("2 Artikel");
    expect((await tile("Keramik")).textContent).toContain("1 Artikel");
    const names = within(dialog)
      .getAllByRole("button")
      .map((button) => button.textContent ?? "");
    expect(names[0]).toContain("Karten");
    expect(names[1]).toContain("Keramik");
    expect(dialog.getAttribute("data-density")).toBe("touch");
  });

  it("shows the loading state until the answer is there", async () => {
    let resolve: (response: Response) => void = () => {};
    const fetchMock = serve(() => new Promise<Response>((done) => (resolve = done)));
    renderDialog();
    expect(screen.getByText("Wird geladen …")).toBeTruthy();
    // The request goes out after the token is read; only then is there something to answer.
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    resolve(json(200, GROUPS));
    await tile("Karten");
    expect(screen.queryByText("Wird geladen …")).toBeNull();
  });

  it("explains that nothing is set up", async () => {
    serve(() => json(200, []));
    renderDialog();
    expect(await screen.findByText(EMPTY)).toBeTruthy();
  });

  it("shows a failed load with a retry that loads again", async () => {
    const user = userEvent.setup();
    let fail = true;
    serve(() => (fail ? json(500, { traceId: "abc" }) : json(200, GROUPS)));
    renderDialog();
    const retry = await screen.findByRole("button", { name: "Erneut versuchen" });
    fail = false;
    await user.click(retry);
    expect(await tile("Karten")).toBeTruthy();
  });
});

describe("CommissionDialog article list", () => {
  it("has the subcategory as heading, lists name, price and plus, and leads back", async () => {
    const user = userEvent.setup();
    serve();
    renderDialog();
    await user.click(await tile("Karten"));

    const dialog = screen.getByRole("dialog", { name: "Karten" });
    expect(within(dialog).getByRole("heading", { name: "Karten" })).toBeTruthy();
    const rows = within(dialog).getAllByRole("listitem");
    expect(rows).toHaveLength(2);
    expect(rows[0]!.textContent).toContain("Karten 3,50 €");
    expect(rows[0]!.textContent).toContain(eur(3.5));
    expect(rows[1]!.textContent).toContain("freier Preis");
    expect(within(dialog).getByRole("button", { name: addName("Karten 3,50 €") })).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Keramik/ })).toBeNull();

    await user.click(within(dialog).getByRole("button", { name: "Zurück zur Auswahl" }));
    expect(screen.getByRole("dialog", { name: "Kommissionsware" })).toBeTruthy();
    expect(await tile("Keramik")).toBeTruthy();
  });

  it("passes the article of the plus button on", async () => {
    const user = userEvent.setup();
    serve();
    const { onPick } = renderDialog();
    await user.click(await tile("Keramik"));
    await user.click(screen.getByRole("button", { name: addName("Schale") }));
    expect(onPick).toHaveBeenCalledTimes(1);
    expect(onPick).toHaveBeenCalledWith(GROUPS[1]!.articles[0]);
  });
});

describe("CommissionDialog keyboard and accessibility", () => {
  it("moves the focus with the views and works with Enter and Escape", async () => {
    const user = userEvent.setup();
    serve();
    const { onPick, onClose } = renderDialog();
    const cards = await tile("Karten");
    await waitFor(() => expect(document.activeElement).toBe(cards));

    await user.keyboard("{Enter}");
    const back = screen.getByRole("button", { name: "Zurück zur Auswahl" });
    expect(document.activeElement).toBe(back);
    await user.tab();
    expect(document.activeElement).toBe(
      screen.getByRole("button", { name: addName("Karten 3,50 €") }),
    );
    await user.keyboard("{Enter}");
    expect(onPick).toHaveBeenCalledTimes(1);

    await user.click(back);
    expect(document.activeElement).toBe(await tile("Karten"));

    // jsdom sends no `cancel` event for Escape, so it is sent here as the browser does.
    fireEvent(screen.getByRole("dialog"), new Event("cancel", { cancelable: true }));
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it("has no axe violation in the tiles and in the list", async () => {
    const user = userEvent.setup();
    serve();
    renderDialog();
    await tile("Karten");
    expect((await axe(document.body)).violations).toEqual([]);
    await user.click(await tile("Karten"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";

async function openSale() {
  const fetchMock = serve();
  renderRoutes(
    [
      {
        path: "/kassa/:id",
        element: (
          <main>
            <SalePage />
          </main>
        ),
      },
    ],
    `/kassa/${REGISTER_ID}`,
  );
  await screen.findByRole("textbox", { name: SCAN_LABEL });
  return fetchMock;
}

const scanField = () => screen.getByRole("textbox", { name: SCAN_LABEL });
const opener = () => screen.getByRole("button", { name: "Kommissionsware" });
const lines = () => screen.queryAllByTestId("basket-line");

describe("Kommissionsware on the sales screen", () => {
  it("adds with plus, closes the dialog and focuses the scan field; again raises the count", async () => {
    const user = userEvent.setup();
    await openSale();
    for (const count of [1, 2]) {
      await user.click(opener());
      await user.click(await tile("Karten"));
      await user.click(screen.getByRole("button", { name: addName("Karten 3,50 €") }));
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      await waitFor(() => expect(document.activeElement).toBe(scanField()));
      expect(lines()).toHaveLength(1);
      expect(
        screen.getByRole("button", { name: `Anzahl Karten 3,50 €: ${count}, ändern` }),
      ).toBeTruthy();
    }
  });

  it("starts with the tiles and loads again on every opening", async () => {
    const user = userEvent.setup();
    const fetchMock = await openSale();
    await user.click(opener());
    await user.click(await tile("Karten"));
    await user.click(screen.getByRole("button", { name: "Abbrechen" }));
    await waitFor(() => expect(document.activeElement).toBe(scanField()));
    await user.click(opener());
    expect(screen.getByRole("dialog", { name: "Kommissionsware" })).toBeTruthy();
    await tile("Karten");
    expect(fetchMock.mock.calls.filter(([url]) => String(url).endsWith(PATH))).toHaveLength(2);
  });

  it("pauses scans while the dialog is open", async () => {
    const user = userEvent.setup();
    const fetchMock = await openSale();
    await user.click(opener());
    await tile("Karten");
    await user.type(scanField(), `${EAN_KERZE}{Enter}`);
    expect(
      fetchMock.mock.calls.filter(([url]) => String(url).includes("/api/articles/lookup")),
    ).toHaveLength(0);
    expect(lines()).toHaveLength(0);
  });

  it("keeps today's message for an article without a stored price", async () => {
    const user = userEvent.setup();
    await openSale();
    await user.click(opener());
    await user.click(await tile("Karten"));
    await user.click(screen.getByRole("button", { name: addName("Karten, freier Preis") }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(
      screen.getByText(
        "Karten, freier Preis hat keinen Verkaufspreis und kann nicht verkauft werden.",
      ),
    ).toBeTruthy();
    expect(lines()).toHaveLength(0);
  });
});
