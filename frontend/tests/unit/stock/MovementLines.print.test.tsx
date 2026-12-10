import { cleanup, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { CANDLE, CANDLE_EAN, PAPER } from "./lookupFixtures";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Delivery editor (MovementLines, deliveries in status draft)";
// spec.md Story 3 acceptance scenarios 1-10; FR-020, FR-021; design guidelines 4 (status bar), 5 (dialogs), 8 (a11y)):
//   - two icon-only RowActionButtons per delivery line between "Summe" and the remove action, tone info, icons
//     `printer` ("Etiketten drucken…") and `printerStack` ("Etiketten für Liefermenge drucken"), accessible name = tooltip;
//   - "Etiketten drucken…" opens the quantity dialog (LabelPrintDialog) for the article, prefilled with the line total
//     rounded up (at least 1);
//   - "Etiketten für Liefermenge drucken" prints a whole total 1-50 at once (POST /api/label-prints, items
//     [{articleId, count}]); a decimal total or a total above 50 opens the quantity dialog instead;
//   - the total is the sum of the counts as currently entered (unsaved input included), an invalid count counts as 0;
//     an empty or 0 total disables only the second button;
//   - while a direct print runs both buttons of the line are disabled and the second reads "Etiketten werden gedruckt …";
//   - outcomes: sent / failed / unknown / network error go to the status bar, errors prefixed „{name}“: ; counts and the
//     autosave are untouched on failure;
//   - no main EAN: both disabled, hint "Keine EAN – keine Etiketten möglich." linked by aria-describedby;
//   - transfers and corrections have no print buttons; print actions need the permission labels.print;
//   - phone: the two buttons sit in the card's action row with the remove action; axe clean.

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const UMLAGERUNG = "00000000-0000-7000-8000-000000000003";
const BRUCH = "0195f6a0-0000-7000-8000-0000000000b1";
const LINE_CANDLE = "0195f6a0-0000-7000-8000-0000000000f1";
const LINE_PAPER = "0195f6a0-0000-7000-8000-0000000000f2";
const EINKAUF = "00000000-0000-7000-8000-000000000001";

const CANDLE_NAME = "Stumpenkerze rot";
const FIRST = `Etiketten drucken für „${CANDLE_NAME}“`;
const SECOND = /Etiketten auf „Laden“ drucken für „Stumpenkerze rot“$/;
const SECOND_BUSY = "Etiketten werden gedruckt …";
const NO_EAN = "Keine EAN – keine Etiketten möglich.";
const LIMIT =
  "Pro Druck sind höchstens 50 Etiketten möglich. Bitte drucken Sie in mehreren Teilen.";
const ROUNDED = "Die Liefermenge 2,5 wurde auf 3 aufgerundet.";
const FAILED_PRINTER_OFFLINE =
  "„Stumpenkerze rot“: Die Etiketten konnten nicht gedruckt werden: Der Etikettendrucker ist nicht erreichbar. Bitte prüfen Sie, ob der Druckdienst im Geschäft läuft.";
const UNKNOWN =
  "„Stumpenkerze rot“: Unklar, ob die Etiketten gedruckt wurden. Bitte prüfen Sie den Drucker, bevor Sie erneut drucken.";
const NETWORK =
  "„Stumpenkerze rot“: Die Etiketten konnten nicht gedruckt werden. Bitte versuchen Sie es erneut.";

const stamp = { at: at(1, 9, 0), by: "Erika Muster" };

/** The default label printer of the last poll: the quick print sends its id (feature 011, T066). */
const DEFAULT_PRINTER = "0195f6a0-0000-7000-8000-0000000000c1";
const printers = [
  {
    id: DEFAULT_PRINTER,
    name: "Laden",
    model: "LW450",
    type: "label",
    isDefault: true,
    status: "ready",
    statusMessage: null,
    statusReportedAt: null,
    available: true,
    certificateNotAfter: null,
  },
];

const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v1"',
  },
];
const locations = [
  { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
  { id: KELLER, name: "Keller", isActive: true, etag: '"l2"' },
];

/** The article as the quantity dialog reads it (`GET /api/articles/{id}`). */
const articleDetails = {
  id: CANDLE.id,
  name: CANDLE_NAME,
  manufacturerNumber: "HK-1043",
  sellingPrice: 9.9,
  buyingPrice: 3.98,
  isActive: true,
  eans: [{ ean: CANDLE_EAN, isCustom: false, isMain: true }],
  etag: '"1"',
};

/** A line's article as the editor carries it: the main EAN is what the labels print. */
const articleOf = (article: {
  id: string;
  name: string;
  isActive: boolean;
  mainEan: string | null;
}) => ({
  id: article.id,
  name: article.name,
  isActive: article.isActive,
  mainEan: article.mainEan,
});
const candleArticle = articleOf(CANDLE);
const paperArticle = articleOf(PAPER);

const line = (
  id: string,
  article: ReturnType<typeof articleOf>,
  counts: [string, number | string][],
) => ({
  id,
  article,
  articleName: article.name,
  counts: counts.map(([locationId, quantity]) => ({ locationId, quantity })),
  available: null,
});

const draftOf = (lines: unknown[]) => ({
  id: MOVEMENT,
  type: "delivery",
  status: "draft",
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: [
    { id: REGAL, name: "Regal", isActive: true },
    { id: KELLER, name: "Keller", isActive: true },
  ],
  lines,
  created: stamp,
  lastChanged: stamp,
  etag: '"d1"',
});

const transferDraft = (lines: unknown[]) => ({
  id: MOVEMENT,
  type: "transfer",
  status: "draft",
  reason: { id: UMLAGERUNG, name: "Umlagerung", fixedKind: "transfer" },
  vendor: null,
  locations: null,
  sourceLocation: { id: KELLER, name: "Keller", isActive: true },
  destinationLocation: { id: REGAL, name: "Regal", isActive: true },
  lines,
  reverts: null,
  revertedBy: null,
  created: stamp,
  lastChanged: stamp,
  etag: '"d1"',
});

const correctionDraft = (lines: unknown[]) => ({
  id: MOVEMENT,
  type: "correction",
  status: "draft",
  reason: { id: BRUCH, name: "Bruch", fixedKind: null },
  vendor: null,
  locations: null,
  sourceLocation: null,
  destinationLocation: null,
  lines,
  reverts: null,
  revertedBy: null,
  created: stamp,
  lastChanged: stamp,
  etag: '"d1"',
});

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "stockMovements.view",
    "stockMovements.edit",
    "labels.print",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

interface Serve {
  draft?: unknown;
  print?: (init: RequestInit) => Promise<Response>;
}

/** Fake server: the fixed lists, the draft, the article for the quantity dialog and the print request. */
function serve({ draft = draftOf([]), print }: Serve = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === "/api/movement-reasons") return Promise.resolve(json(200, []));
    if (method === "GET" && path === "/api/printers") return Promise.resolve(json(200, printers));
    if (method === "GET" && path === "/api/stock-movements/open-count")
      return Promise.resolve(json(200, { count: 0 }));
    if (method === "GET" && path === "/api/articles/lookup")
      return Promise.resolve(json(200, { kind: "text", matches: [], matchCount: 0 }));
    if (method === "GET" && path === `/api/articles/${CANDLE.id}`)
      return Promise.resolve(json(200, articleDetails, { ETag: '"1"' }));
    if (method === "GET" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, draft, { ETag: '"d1"' }));
    if (method === "PUT" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, draft, { ETag: '"d2"' }));
    if (method === "POST" && path === "/api/label-prints")
      return print
        ? print(init ?? {})
        : Promise.resolve(json(200, { outcome: "sent", articleCount: 1, labelCount: 1 }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const printBodies = () =>
  fetchMock.mock.calls
    .filter(([url]) => url === "/api/label-prints")
    .map(([, init]) => JSON.parse((init as RequestInit).body as string));
const saveCount = () =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === "PUT")
    .length;

const countField = (location: string) =>
  screen.getByRole("spinbutton", { name: `${location}: Menge ${CANDLE_NAME}` }) as HTMLInputElement;
const firstButton = () => screen.getByRole("button", { name: FIRST }) as HTMLButtonElement;
const secondButton = () => screen.getByRole("button", { name: SECOND }) as HTMLButtonElement;
const isDisabled = (element: HTMLElement) =>
  (element as HTMLButtonElement).disabled || element.getAttribute("aria-disabled") === "true";
/** The hint a disabled print button points to (`aria-describedby`). */
const hintOf = (element: HTMLElement) => {
  const id = element.getAttribute("aria-describedby");
  return id === null ? null : document.getElementById(id)?.textContent;
};

/** Opens the editor for the draft and waits until its line table is there. */
async function openEditor(draft: unknown, options: Omit<Serve, "draft"> = {}) {
  serve({ draft, ...options });
  renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
  await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });
  // The quick print names the default printer of the first poll: wait for it, so the names below are the settled ones.
  if ((draft as { type?: string }).type === "delivery") {
    await screen.findAllByRole("button", { name: /auf „Laden“ drucken/ });
  }
}

const candleDraft = (regal: number | string, keller: number | string) =>
  draftOf([
    line(LINE_CANDLE, candleArticle, [
      [REGAL, regal],
      [KELLER, keller],
    ]),
  ]);

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

/** Control: the same line in a delivery shows the buttons, so an absent button elsewhere is about the type or permission. */
async function expectPrintActionsOnDelivery() {
  serve({ draft: candleDraft(6, 18) });
  renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
  expect(await screen.findByRole("button", { name: FIRST })).toBeTruthy();
  cleanup();
}

describe("Delivery line print actions (US3, T063)", () => {
  it("offers two icon buttons per line between Summe and remove, named and titled with the article", async () => {
    await openEditor(candleDraft(6, 18));

    const table = screen.getByRole("table", { name: "Artikel dieser Lagerbewegung" });
    const row = within(table).getByRole("row", { name: /Stumpenkerze rot/ });
    const first = firstButton();
    const second = secondButton();
    const remove = within(row).getByRole("button", { name: `${CANDLE_NAME} entfernen` });
    const sum = within(row).getByText("24");

    expect(first.getAttribute("title")).toBe(FIRST);
    expect(second.getAttribute("title")).toBe(
      "24 Etiketten auf „Laden“ drucken für „Stumpenkerze rot“",
    );
    expect(first.getAttribute("data-tone")).toBe("info");
    expect(second.getAttribute("data-tone")).toBe("info");
    // Between "Summe" and the remove action, in this order.
    expect(sum.compareDocumentPosition(first) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(first.compareDocumentPosition(second) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(second.compareDocumentPosition(remove) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("uses two clearly different icons for the two actions", async () => {
    await openEditor(candleDraft(6, 18));

    const firstIcon = firstButton().querySelector("svg")?.outerHTML;
    const secondIcon = secondButton().querySelector("svg")?.outerHTML;
    expect(firstIcon).toBeTruthy();
    expect(secondIcon).toBeTruthy();
    expect(firstIcon).not.toBe(secondIcon);
  });

  it("'Etiketten drucken…' opens the quantity dialog for the article, prefilled with the line total", async () => {
    await openEditor(candleDraft(6, 18));

    await userEvent.click(firstButton());

    const dialog = await screen.findByRole("dialog", { name: "Etiketten drucken" });
    expect(await within(dialog).findByText(CANDLE_NAME)).toBeTruthy();
    expect(
      (within(dialog).getByRole("textbox", { name: "Anzahl Etiketten" }) as HTMLInputElement).value,
    ).toBe("24");
    expect(printBodies()).toHaveLength(0);
  });

  it("'Etiketten drucken…' prefills 1 when the line total is 0", async () => {
    await openEditor(candleDraft(0, 0));

    await userEvent.click(firstButton());

    const dialog = await screen.findByRole("dialog", { name: "Etiketten drucken" });
    await within(dialog).findByText(CANDLE_NAME);
    expect(
      (within(dialog).getByRole("textbox", { name: "Anzahl Etiketten" }) as HTMLInputElement).value,
    ).toBe("1");
  });

  it("'Etiketten für Liefermenge drucken' with a whole total of 1 to 50 prints at once without a dialog", async () => {
    await openEditor(candleDraft(6, 18));

    await userEvent.click(secondButton());

    expect(await screen.findByText("24 Etiketten für „Stumpenkerze rot“ gedruckt.")).toBeTruthy();
    expect(printBodies()).toHaveLength(1);
    expect(printBodies()[0].items).toEqual([{ articleId: CANDLE.id, count: 24 }]);
    expect(printBodies()[0].printerId).toBe(DEFAULT_PRINTER);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("a decimal total opens the quantity dialog prefilled with the rounded-up value and the hint, and prints nothing yet", async () => {
    await openEditor(candleDraft(2.5, 0));

    expect(secondButton().getAttribute("title")).toBe(
      "3 Etiketten auf „Laden“ drucken für „Stumpenkerze rot“",
    );
    await userEvent.click(secondButton());

    const dialog = await screen.findByRole("dialog", { name: "Etiketten drucken" });
    expect(
      (within(dialog).getByRole("textbox", { name: "Anzahl Etiketten" }) as HTMLInputElement).value,
    ).toBe("3");
    expect(within(dialog).getByText(ROUNDED)).toBeTruthy();
    expect(printBodies()).toHaveLength(0);
  });

  it("a total above 50 opens the quantity dialog with the limit message and prints nothing", async () => {
    await openEditor(candleDraft(40, 20));

    await userEvent.click(secondButton());

    const dialog = await screen.findByRole("dialog", { name: "Etiketten drucken" });
    expect(within(dialog).getByText(LIMIT)).toBeTruthy();
    expect(
      (within(dialog).getByRole("textbox", { name: "Anzahl Etiketten" }) as HTMLInputElement).value,
    ).toBe("60");
    expect(printBodies()).toHaveLength(0);
  });

  it("an empty or 0 total disables only the second button", async () => {
    await openEditor(candleDraft(0, 0));

    expect(isDisabled(secondButton())).toBe(true);
    expect(isDisabled(firstButton())).toBe(false);

    await userEvent.click(secondButton());

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(printBodies()).toHaveLength(0);
  });

  it("an emptied total disables the second button too, and a non-number counts as 0", async () => {
    await openEditor(candleDraft(6, 18));

    await userEvent.clear(countField("Regal"));
    await userEvent.clear(countField("Keller"));

    expect(isDisabled(secondButton())).toBe(true);
    expect(isDisabled(firstButton())).toBe(false);
  });

  it("the total follows the counts as they are typed, before anything is saved", async () => {
    await openEditor(candleDraft(6, 18));

    await userEvent.clear(countField("Regal"));
    await userEvent.type(countField("Regal"), "10");

    expect(secondButton().getAttribute("title")).toBe(
      "28 Etiketten auf „Laden“ drucken für „Stumpenkerze rot“",
    );

    await userEvent.clear(countField("Regal"));
    await userEvent.type(countField("Regal"), "x");

    expect(secondButton().getAttribute("title")).toBe(
      "18 Etiketten auf „Laden“ drucken für „Stumpenkerze rot“",
    );
  });

  it("while a direct print runs both buttons of the line are disabled and the second reads 'Etiketten werden gedruckt …'", async () => {
    await openEditor(candleDraft(6, 18), { print: () => new Promise<Response>(() => {}) });

    await userEvent.click(secondButton());

    const busy = await screen.findByRole("button", { name: SECOND_BUSY });
    expect(isDisabled(busy)).toBe(true);
    expect(isDisabled(firstButton())).toBe(true);
    expect(printBodies()).toHaveLength(1);
  });

  it("a failed direct print reports the printer reason in the status bar, prefixed with the name, and keeps counts and saves", async () => {
    await openEditor(candleDraft(6, 18), {
      print: () =>
        Promise.resolve(
          json(200, {
            outcome: "failed",
            reason: "printerOffline",
            articleCount: 1,
            labelCount: 24,
          }),
        ),
    });
    const saves = saveCount();

    await userEvent.click(secondButton());

    expect(await screen.findByText(FAILED_PRINTER_OFFLINE)).toBeTruthy();
    expect(countField("Regal").value).toBe("6");
    expect(countField("Keller").value).toBe("18");
    expect(saveCount()).toBe(saves);
    // Retry is possible: the buttons are available again.
    expect(isDisabled(secondButton())).toBe(false);
    expect(isDisabled(firstButton())).toBe(false);
  });

  it.each([
    [
      "an unknown outcome",
      () => Promise.resolve(json(200, { outcome: "unknown", articleCount: 1, labelCount: 24 })),
      UNKNOWN,
    ],
    ["a network error", () => Promise.reject(new TypeError("Failed to fetch")), NETWORK],
  ])("%s goes to the status bar with the prefixed text", async (_name, print, expected) => {
    await openEditor(candleDraft(6, 18), { print });

    await userEvent.click(secondButton());

    expect(await screen.findByText(expected)).toBeTruthy();
    expect(countField("Regal").value).toBe("6");
    expect(countField("Keller").value).toBe("18");
  });

  it("a line without a main EAN disables both buttons with the hint linked by aria-describedby", async () => {
    await openEditor(draftOf([line(LINE_PAPER, paperArticle, [[REGAL, 4]])]));

    const first = screen.getByRole("button", {
      name: /Etiketten drucken für „Kerzenstummel weiß“/,
    });
    const second = screen.getByRole("button", {
      name: /Etiketten auf „Laden“ drucken für „Kerzenstummel weiß“$/,
    });

    for (const button of [first, second]) {
      expect(isDisabled(button)).toBe(true);
      expect(hintOf(button)).toBe(NO_EAN);
    }
    // The hint is visible on the page (muted, next to the article), not only announced to assistive technology.
    const hint = screen.getByText(NO_EAN);
    expect(hint.isConnected).toBe(true);
    expect(getComputedStyle(hint).display).not.toBe("none");
    expect(getComputedStyle(hint).visibility).not.toBe("hidden");
    expect(hint.id).toBe(first.getAttribute("aria-describedby"));
    expect(hint.id).toBe(second.getAttribute("aria-describedby"));
    await userEvent.click(second);
    expect(printBodies()).toHaveLength(0);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("transfers offer no print buttons", async () => {
    await expectPrintActionsOnDelivery();
    await openEditor(
      transferDraft([
        {
          id: LINE_CANDLE,
          article: candleArticle,
          articleName: CANDLE_NAME,
          location: null,
          quantity: 2,
          enteredAs: null,
          baseStock: null,
          available: 5,
        },
      ]),
    );

    expect(screen.queryAllByRole("button", { name: /Etiketten/ })).toHaveLength(0);
  });

  it("corrections offer no print buttons", async () => {
    await expectPrintActionsOnDelivery();
    await openEditor(
      correctionDraft([
        {
          id: LINE_CANDLE,
          article: candleArticle,
          articleName: CANDLE_NAME,
          location: { id: REGAL, name: "Regal", isActive: true },
          quantity: 3,
          enteredAs: "change",
          baseStock: 5,
          available: 5,
        },
      ]),
    );

    expect(screen.queryAllByRole("button", { name: /Etiketten/ })).toHaveLength(0);
  });

  it("without the permission labels.print there are no print buttons", async () => {
    await expectPrintActionsOnDelivery();
    const withoutPrint: CurrentUser = {
      ...user,
      permissions: user.permissions.filter((p) => p !== "labels.print"),
    };
    serve({ draft: candleDraft(6, 18) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, withoutPrint);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(screen.queryAllByRole("button", { name: /Etiketten/ })).toHaveLength(0);
  });

  it("on a phone the two buttons sit in the card's action row with the remove action", async () => {
    setViewport(true);
    serve({ draft: candleDraft(6, 18) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    const first = await screen.findByRole("button", { name: FIRST });
    const remove = screen.getByRole("button", { name: `${CANDLE_NAME} entfernen` });
    await screen.findByRole("button", { name: SECOND });

    expect(first.parentElement).toBe(remove.parentElement);
    expect(secondButton().parentElement).toBe(remove.parentElement);
  });

  it("has no accessibility violations with the print buttons, in a line with a main EAN and one without", async () => {
    await openEditor(
      draftOf([
        line(LINE_CANDLE, candleArticle, [
          [REGAL, 6],
          [KELLER, 18],
        ]),
        line(LINE_PAPER, paperArticle, [[REGAL, 4]]),
      ]),
    );
    await waitFor(() => expect(secondButton()).toBeTruthy());

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
