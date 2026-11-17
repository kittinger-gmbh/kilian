import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";
import { admin, json, renderAt } from "../detailsTestUtils";
import { CANDLE_EAN } from "./lookupFixtures";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Movement editor" and "Dialogs"; spec US5, research R6, R9, R12):
//   - `/start/umlagern`: header "Von" and "Nach" (active locations; the other's choice is left out); the lookup stays
//     disabled with "Bitte zuerst beide Lagerorte wählen." until both are chosen.
//   - the lookup covers all vendors (`locationId` = the source, no `vendorId`); no create prompt on a miss, only
//     "Kein Artikel gefunden.".
//   - the preview shows "Bestand" at the source; the lines have "Bestand {Von}" and "Menge"; a count above the stock
//     says "Nur {n} vorhanden." while typing.
//   - finalize: "Umlagerung abschließen?" with "{lines} Artikel, insgesamt {total} Stück, von {from} nach {to}.".
//   - "Abschließen" is disabled while the draft has problems; the first one is the hint it points to. A count above the
//     stock at the source disables it ("Eine Menge ist größer als der Bestand am Quelllagerort.").
//   - a 409 `insufficientStock` opens "Bestand hat sich geändert" listing "„{article}“ in {location}: vorhanden {available}".
// The texts are the German wording of the contract; the editor's keys are added with the editor (T072).

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d2";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const ALTLAGER = "00000000-0000-0000-0000-0000000000e3";
const UMLAGERUNG = "00000000-0000-7000-8000-000000000003";
const CANDLE = "0195f6a0-0000-7000-8000-0000000000a1";
const PAPER = "0195f6a0-0000-7000-8000-0000000000a2";
const LINE_CANDLE = "0195f6a0-0000-7000-8000-0000000000f1";
const LINE_PAPER = "0195f6a0-0000-7000-8000-0000000000f2";

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };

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
  { id: ALTLAGER, name: "Altlager", isActive: false, etag: '"l3"' },
];

const articleRef = (id: string, name: string, isActive = true) => ({
  id,
  name,
  isActive,
});

/** A transfer line: the article, the count (empty while not typed) and the stock at the source it was read with. */
const line = (
  id: string,
  article: ReturnType<typeof articleRef>,
  quantity: number | null,
  available: number,
) => ({
  id,
  article,
  articleName: article.name,
  location: null,
  quantity,
  enteredAs: null,
  baseStock: null,
  available,
});

/** A transfer draft from Keller to Regal (both chosen unless `null`). */
const transferDraft = (
  lines: unknown[],
  source: string | null = KELLER,
  destination: string | null = REGAL,
) => ({
  id: MOVEMENT,
  type: "transfer",
  status: "draft",
  reason: { id: UMLAGERUNG, name: "Umlagerung", fixedKind: "transfer" },
  vendor: null,
  locations: null,
  sourceLocation: source ? { id: source, name: "Keller", isActive: true } : null,
  destinationLocation: destination ? { id: destination, name: "Regal", isActive: true } : null,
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
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

/**
 * Fake server: the fixed lists, a movement (`draft`), the lookup answer and the answers of finalizing (in order; the last one
 * repeats).
 */
function serve(
  options: {
    draft?: ReturnType<typeof transferDraft>;
    lookup?: unknown;
    finalize?: Array<{ status: number; body: unknown }>;
  } = {},
) {
  const finalizeAnswers = [...(options.finalize ?? [])];
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === "/api/stock-movements/open-count")
      return Promise.resolve(json(200, { count: 0 }));
    if (method === "GET" && path === "/api/articles/lookup")
      return Promise.resolve(
        json(200, options.lookup ?? { kind: "text", matches: [], matchCount: 0 }),
      );
    if (method === "GET" && path === `/api/stock-movements/${MOVEMENT}` && options.draft)
      return Promise.resolve(json(200, options.draft, { ETag: '"d1"' }));
    if (method === "POST" && path === "/api/stock-movements")
      return Promise.resolve(
        json(201, transferDraft([]), {
          ETag: '"d1"',
          Location: `/api/stock-movements/${MOVEMENT}`,
        }),
      );
    if (method === "PUT" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, options.draft ?? transferDraft([]), { ETag: '"d2"' }));
    if (method === "POST" && path === `/api/stock-movements/${MOVEMENT}/finalize`) {
      const answer = finalizeAnswers.length > 1 ? finalizeAnswers.shift()! : finalizeAnswers[0];
      return Promise.resolve(json(answer?.status ?? 200, answer?.body ?? {}));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const from = () => screen.getByRole("combobox", { name: /^Von/ });
const to = () => screen.getByRole("combobox", { name: /^Nach/ });
const finalizeButton = () =>
  screen.getByRole("button", { name: "Abschließen" }) as HTMLButtonElement;
/** The hint the disabled "Abschließen" points to (`aria-describedby`). */
const finalizeHint = () => {
  const id = finalizeButton().getAttribute("aria-describedby");
  return id === null ? null : document.getElementById(id)?.textContent;
};
const lookupField = () =>
  screen.getByRole("textbox", { name: "Artikel suchen (EAN, Herstellerartikelnummer oder Name)" });

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Transfer editor (US5)", () => {
  it("Von and Nach offer the active locations, and each one leaves out the other's choice", async () => {
    serve();
    renderAt("/start/umlagern", user);

    await waitFor(async () => expect(await optionTextsOf(from())).toContain("Keller"));
    expect(await optionTextsOf(from())).not.toContain("Altlager");

    await chooseOption(from(), "Keller");

    expect(await optionTextsOf(to())).toEqual(["Regal"]);
  });

  it("the lookup waits until both locations are chosen", async () => {
    serve();
    renderAt("/start/umlagern", user);

    await waitFor(() => expect((lookupField() as HTMLInputElement).disabled).toBe(true));
    expect(screen.getByText("Bitte zuerst beide Lagerorte wählen.")).toBeTruthy();
    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Bitte Von wählen.");

    await chooseOption(from(), "Keller");
    await chooseOption(to(), "Regal");

    await waitFor(() => expect((lookupField() as HTMLInputElement).disabled).toBe(false));
  });

  it("the lookup covers all vendors and asks for the stock at the source", async () => {
    serve({ draft: transferDraft([]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await waitFor(() => expect((lookupField() as HTMLInputElement).disabled).toBe(false));

    await userEvent.type(lookupField(), "Kerze{Enter}");

    await waitFor(() => {
      const lookups = fetchMock.mock.calls
        .map((call) => String(call[0]))
        .filter((url) => url.startsWith("/api/articles/lookup"));
      expect(lookups.length).toBeGreaterThan(0);
      expect(lookups[0]).toContain(`locationId=${KELLER}`);
      expect(lookups[0]).not.toContain("vendorId");
    });
  });

  it("a miss says so and offers no create prompt", async () => {
    serve({ draft: transferDraft([]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await waitFor(() => expect((lookupField() as HTMLInputElement).disabled).toBe(false));

    await userEvent.type(lookupField(), "Gibtsnicht{Enter}");

    expect(await screen.findByText("Kein Artikel gefunden.")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Neuen Artikel anlegen" })).toBeNull();
    expect(
      screen.queryByRole("button", { name: "Keiner passt – neuen Artikel anlegen" }),
    ).toBeNull();
  });

  it("the preview shows the stock at the source as Bestand", async () => {
    serve({
      draft: transferDraft([]),
      lookup: {
        kind: "text",
        matches: [
          {
            id: CANDLE,
            name: "Stumpenkerze rot",
            vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
            categoryDisplayName: "Kerzen",
            isActive: true,
            eans: [CANDLE_EAN],
            stockTotal: 12,
            stockAtLocation: 5,
          },
        ],
        matchCount: 1,
      },
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await waitFor(() => expect((lookupField() as HTMLInputElement).disabled).toBe(false));

    await userEvent.type(lookupField(), "Kerze{Enter}");

    const preview = await screen.findByRole("grid");
    const headers = within(preview)
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers).toContain("Bestand");
    expect(within(preview).getByRole("gridcell", { name: "5" })).toBeTruthy();
  });

  it("lines show Bestand {Von} and Menge; a count above the stock says how many there are", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    serve({ draft: transferDraft([line(LINE_CANDLE, candle, null, 5)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    const table = await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });
    const headers = within(table)
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers).toEqual(expect.arrayContaining(["Bestand Keller", "Menge"]));
    expect(within(table).getByRole("cell", { name: "5" })).toBeTruthy();

    await userEvent.type(
      within(table).getByRole("spinbutton", { name: "Menge Stumpenkerze rot" }),
      "7",
    );

    expect(await screen.findByText("Nur 5 vorhanden.")).toBeTruthy();
    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Eine Menge ist größer als der Bestand am Quelllagerort.");
  });

  it("Abschließen is disabled for a zero count, and enabled once the count fits the stock", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    serve({ draft: transferDraft([line(LINE_CANDLE, candle, 0, 5)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    const count = await screen.findByRole("spinbutton", { name: "Menge Stumpenkerze rot" });

    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Bitte mindestens eine Menge größer als 0 eingeben.");

    await userEvent.clear(count);
    await userEvent.type(count, "5");

    await waitFor(() => expect(finalizeButton().disabled).toBe(false));
    expect(finalizeHint()).toBeNull();
  });

  it("the footer counts the lines and the total moved", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    const paper = articleRef(PAPER, "Geschenkpapier");
    serve({
      draft: transferDraft([line(LINE_CANDLE, candle, 3, 5), line(LINE_PAPER, paper, 2, 4)]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    expect(await screen.findByText("2 Artikel, Summe 5")).toBeTruthy();
  });

  it("the finalize dialog summarises the transfer with its locations", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    const paper = articleRef(PAPER, "Geschenkpapier");
    serve({
      draft: transferDraft([line(LINE_CANDLE, candle, 3, 5), line(LINE_PAPER, paper, 2, 4)]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("2 Artikel, Summe 5");

    expect(finalizeButton().disabled).toBe(false);
    await userEvent.click(finalizeButton());

    const dialog = await screen.findByRole("alertdialog", { name: "Umlagerung abschließen?" });
    expect(dialog.textContent ?? "").toContain(
      "2 Artikel, insgesamt 5 Stück, von Keller nach Regal.",
    );
    expect(dialog.textContent ?? "").toContain(
      "Danach kann die Lagerbewegung nicht mehr geändert werden.",
    );
  });

  it("a refused finalize with insufficient stock lists the lines and their stock", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    serve({
      // The line fits the stock the client knows (5); the server refuses it anyway, as if the stock had changed meanwhile.
      draft: transferDraft([line(LINE_CANDLE, candle, 4, 5)]),
      finalize: [
        {
          status: 409,
          body: {
            code: "insufficientStock",
            lines: [{ lineId: LINE_CANDLE, articleId: CANDLE, locationId: KELLER, available: 5 }],
          },
        },
      ],
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(screen.getByRole("button", { name: "Abschließen" }));
    const finalize = await screen.findByRole("alertdialog", { name: "Umlagerung abschließen?" });
    await userEvent.click(within(finalize).getByRole("button", { name: "Abschließen" }));

    const refusal = await screen.findByRole("alertdialog", { name: "Bestand hat sich geändert" });
    expect(refusal.textContent ?? "").toContain("„Stumpenkerze rot“ in Keller: vorhanden 5");
    expect(within(refusal).getByRole("button", { name: "Prüfen" })).toBeTruthy();
    expect(within(refusal).queryByRole("button", { name: "Trotzdem abschließen" })).toBeNull();
  });

  it("has no accessibility violations on a new transfer", async () => {
    serve();
    renderAt("/start/umlagern", user);
    await waitFor(() => expect(from().getAttribute("aria-disabled")).not.toBe("true"));

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
