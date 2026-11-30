import { cleanup, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { KASSE } from "../labels/labelTestUtils";
import { CANDLE, CANDLE_EAN, PAPER } from "./lookupFixtures";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Finalized delivery (MovementDetailsPage)"; spec.md FR-021a and
// Story 3 acceptance scenario 11):
//   - header action "Alle Etiketten drucken" (outline rust, printer icon and text) for finalized deliveries, also after a
//     revert; never for transfers, corrections or discarded drafts;
//   - disabled when no line has a main EAN, with the hint "Keine Artikel mit EAN.";
//   - the action opens the bulk dialog "Alle Etiketten drucken" (BulkLabelPrintDialog).

const DELIVERY = "0195f6a0-0000-7000-8000-0000000000d1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const EINKAUF = "00000000-0000-7000-8000-000000000001";
const UMLAGERUNG = "00000000-0000-7000-8000-000000000003";
const STORNO = "00000000-0000-7000-8000-000000000004";
const LINE = "0195f6a0-0000-7000-8000-0000000000f1";
const LINE_NO_EAN = "0195f6a0-0000-7000-8000-0000000000f2";
const REVERT = "0195f6a0-0000-7000-8000-0000000000d3";
const STORNO_DRAFT = "0195f6a0-0000-7000-8000-0000000000d4";

const ACTION = "Alle Etiketten drucken";
const NO_EAN = "Keine Artikel mit EAN.";

const finalizedStamp = { at: at(1, 9, 0), by: "Erika Muster" };

const withEan = (article: { id: string; name: string }, mainEan: string | null) => ({
  id: article.id,
  name: article.name,
  isActive: true,
  mainEan,
});

const delivery = (overrides: Record<string, unknown> = {}) => ({
  id: DELIVERY,
  type: "delivery",
  status: "finalized",
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: [
    { id: REGAL, name: "Regal", isActive: true },
    { id: KELLER, name: "Keller", isActive: true },
  ],
  lines: [
    {
      id: LINE,
      article: withEan(CANDLE, CANDLE_EAN),
      articleName: CANDLE.name,
      counts: [
        { locationId: REGAL, quantity: 12 },
        { locationId: KELLER, quantity: 0 },
      ],
      available: null,
    },
  ],
  created: { at: at(1, 8, 30), by: "Erika Muster" },
  lastChanged: { at: at(1, 8, 55), by: "Erika Muster" },
  finalized: finalizedStamp,
  etag: '"d1"',
  ...overrides,
});

const withoutEan = () =>
  delivery({
    lines: [
      {
        id: LINE_NO_EAN,
        article: withEan(PAPER, null),
        articleName: PAPER.name,
        counts: [{ locationId: REGAL, quantity: 4 }],
        available: null,
      },
    ],
  });

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "stockMovements.view",
    "stockMovements.edit",
    "labels.print",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

/** Fake server: the movement, its history, the article for the quantity dialog and the print request. */
function serve(movement: unknown | null) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === `/api/stock-movements/${DELIVERY}` && movement === null)
      return Promise.resolve(new Response(null, { status: 404 }));
    if (method === "GET" && path.startsWith("/api/stock-movements/") && !path.endsWith("/history"))
      return Promise.resolve(json(200, movement, { ETag: '"d1"' }));
    if (method === "GET" && path === "/api/printers") return Promise.resolve(json(200, [KASSE]));
    if (method === "GET" && path.endsWith("/history")) return Promise.resolve(json(200, []));
    if (method === "POST" && path === "/api/label-prints")
      return Promise.resolve(json(200, { outcome: "sent", articleCount: 1, labelCount: 12 }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const actionOf = () => screen.queryByRole("button", { name: ACTION });

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

/** Control: the finalized delivery shows the action, so an absent action elsewhere is about the type, state or permission. */
async function expectActionOnDelivery() {
  serve(delivery());
  renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
  expect(await screen.findByRole("button", { name: ACTION })).toBeTruthy();
  cleanup();
}

describe("Finalized delivery: Alle Etiketten drucken (US3, T065)", () => {
  it("shows the action with the printer icon and text for a finalized delivery", async () => {
    serve(delivery());
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });

    // Enabled only once the mocked /api/printers poll has answered (usePrintAvailability).
    await waitFor(() => expect((actionOf() as HTMLButtonElement).disabled).toBe(false));
    const action = actionOf() as HTMLButtonElement;
    expect(action).toBeTruthy();
    expect(action.textContent).toBe(ACTION);
    expect(action.querySelector("svg")).not.toBeNull();
    expect(action.getAttribute("aria-disabled")).not.toBe("true");
  });

  it.each([
    [
      "a finalized delivery that was reverted and whose revert is still a draft",
      {
        revertedBy: {
          id: STORNO_DRAFT,
          type: "correction",
          status: "draft",
          createdAt: at(3, 7, 5),
        },
      },
    ],
    [
      "a finalized delivery whose revert is finalized",
      {
        revertedBy: {
          id: STORNO_DRAFT,
          type: "correction",
          status: "finalized",
          createdAt: at(3, 7, 5),
        },
      },
    ],
  ])("shows the action also for %s", async (_name, overrides) => {
    serve(delivery(overrides));
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });

    expect(actionOf()).toBeTruthy();
  });

  it.each([
    [
      "a finalized transfer",
      delivery({
        type: "transfer",
        reason: { id: UMLAGERUNG, name: "Umlagerung", fixedKind: "transfer" },
        vendor: undefined,
        locations: undefined,
        sourceLocation: { id: KELLER, name: "Keller", isActive: true },
        destinationLocation: { id: REGAL, name: "Regal", isActive: true },
        lines: [],
      }),
    ],
    [
      "a finalized correction",
      delivery({
        id: REVERT,
        type: "correction",
        reason: { id: STORNO, name: "Storno", fixedKind: "reversal" },
        vendor: undefined,
        locations: undefined,
        lines: [],
      }),
    ],
  ])("never shows the action for %s", async (_name, movement) => {
    await expectActionOnDelivery();
    serve(movement);
    renderAt(`/start/lagerbewegungen/${movement.id}`, user);
    await screen.findByRole("heading", { level: 1 });

    expect(actionOf()).toBeNull();
  });

  it("never shows the action for a discarded draft", async () => {
    await expectActionOnDelivery();
    serve(null);
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("alert");

    expect(actionOf()).toBeNull();
  });

  it("is disabled with the hint 'Keine Artikel mit EAN.' when no line has a main EAN", async () => {
    serve(withoutEan());
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });

    const action = actionOf() as HTMLButtonElement;
    expect(action).toBeTruthy();
    expect(action.disabled || action.getAttribute("aria-disabled") === "true").toBe(true);
    expect(screen.getByText(NO_EAN)).toBeTruthy();
  });

  it("opens the bulk dialog 'Alle Etiketten drucken'", async () => {
    serve(delivery());
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });

    await userEvent.click(actionOf() as HTMLButtonElement);

    expect(await screen.findByRole("dialog", { name: ACTION })).toBeTruthy();
  });

  it("prints all labels as one job and reports the German sentence in the status bar", async () => {
    serve(delivery());
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });

    await userEvent.click(actionOf() as HTMLButtonElement);
    const dialog = await screen.findByRole("dialog", { name: ACTION });
    await waitFor(() =>
      expect(within(dialog).getByRole("combobox", { name: /Drucker/ }).textContent).toContain(
        "Kasse",
      ),
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    const sentence = await screen.findByText("12 Etiketten für 1 Artikel auf „Kasse“ gedruckt.");
    expect(sentence.closest('[role="status"]')).not.toBeNull();
    expect(screen.queryByRole("dialog", { name: ACTION })).toBeNull();

    const printCall = fetchMock.mock.calls.find(([url]) => url === "/api/label-prints");
    expect(printCall).toBeDefined();
    expect(JSON.parse((printCall![1] as RequestInit).body as string).items).toEqual([
      { articleId: CANDLE.id, count: 12 },
    ]);
  });

  it("hides the action without the permission labels.print", async () => {
    await expectActionOnDelivery();
    const withoutPrint: CurrentUser = {
      ...user,
      permissions: user.permissions.filter((p) => p !== "labels.print"),
    };
    serve(delivery());
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, withoutPrint);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });

    expect(actionOf()).toBeNull();
  });
});
