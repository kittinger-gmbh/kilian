import { cleanup, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Movement details"; tasks T084):
//   - "Zurück"; h1 "{Typ} vom {dd.MM.yyyy}, {HH:mm}" plus the badge "Abgeschlossen"/"Storniert"; "Stornieren" (with stockMovements.edit, hidden when reverted).
//   - data block: Art, Grund, Lieferant / Von / Nach / Lagerorte, Abgeschlossen (date, by), Storniert durch /
//     Storno in Vorbereitung / Storno zu (links); read-only lines; stamps; h2 "Verlauf" with the movement field
//     labels and the events "Angelegt", "Geändert", "Abgeschlossen", "Verworfen".
//   - "Stornieren" → "Lagerbewegung stornieren?" → "Storno vorbereiten" creates the revert and opens its draft.
//   - alreadyReverted: "Für diese Lagerbewegung gibt es bereits ein Storno ({Titel})." with a link.

const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const CANDLE = "0195f6a0-0000-7000-8000-0000000000c1";
const EINKAUF = "00000000-0000-7000-8000-000000000001";
const DELIVERY = "0195f6a0-0000-7000-8000-0000000000d1";
const REVERT = "0195f6a0-0000-7000-8000-0000000000d3";
const STORNO_DRAFT = "0195f6a0-0000-7000-8000-0000000000d4";
const LINE = "0195f6a0-0000-7000-8000-0000000000f1";

const finalizedStamp = { at: at(1, 9, 0), by: "Erika Muster" };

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
      article: { id: CANDLE, name: "Stumpenkerze rot", isActive: true },
      articleName: "Stumpenkerze rot",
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

const historyEntries = [
  {
    id: 3,
    event: "Finalized",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [{ field: "totalQuantity", old: null, new: 12 }],
  },
  {
    id: 2,
    event: "Changed",
    occurredAt: at(1, 8, 55),
    by: "Erika Muster",
    changes: [
      {
        field: "line",
        old: null,
        new: {
          article: { id: CANDLE, name: "Stumpenkerze rot" },
          counts: [{ location: { id: REGAL, name: "Regal" }, quantity: 12 }],
        },
      },
    ],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 8, 30),
    by: "Erika Muster",
    changes: [{ field: "vendor", old: null, new: { id: DEKOWELT, name: "Dekowelt" } }],
  },
];

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

const viewer: CurrentUser = {
  ...user,
  permissions: ["sections.start.view", "stockMovements.view"] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

interface Serve {
  movement?: unknown;
  revert?: Response;
  history?: unknown;
}

function serve({ movement = delivery(), revert, history = historyEntries }: Serve = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path.startsWith("/api/stock-movements/") && !path.endsWith("/history"))
      return Promise.resolve(json(200, movement, { ETag: '"d1"' }));
    if (method === "GET" && path.endsWith("/history")) return Promise.resolve(json(200, history));
    if (method === "POST" && path === `/api/stock-movements/${DELIVERY}/revert`)
      return Promise.resolve(
        revert ??
          json(
            201,
            {
              id: REVERT,
              created: { at: at(2, 10, 15), by: "Erika Muster" },
              type: "correction",
              status: "draft",
              reason: null,
              lines: [],
              etag: '"r1"',
            },
            { ETag: '"r1"' },
          ),
      );
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(
        json(200, [{ id: REGAL, name: "Regal", isActive: true, etag: '"l1"' }]),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Movement details (US7)", () => {
  it("shows the title, the back link and the data block of a finalized delivery", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);

    expect(
      await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ }),
    ).toBeTruthy();
    expect(screen.getByRole("link", { name: "Zurück" })).toBeTruthy();
    const data = screen.getByText("Lieferant", { selector: "dt" }).closest("dl")!;
    expect(text(data)).toContain("Lieferung");
    expect(text(data)).toContain("Einkauf");
    expect(text(data)).toContain("Dekowelt");
    expect(text(data)).toContain("Regal, Keller");
    expect(text(data)).toContain("01.03.2026, 09:00 von Erika Muster");
  });

  it("shows the lines read-only with a column per location and the total", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    const table = screen.getByRole("table", { name: "Artikel dieser Lagerbewegung" });
    expect(
      within(table)
        .getAllByRole("columnheader")
        .map((c) => text(c)),
    ).toEqual(["Artikel", "Regal", "Keller", "Summe"]);
    expect(text(table)).toContain("Stumpenkerze rot");
    expect(within(table).queryAllByRole("spinbutton")).toEqual([]);
    expect(within(table).queryAllByRole("textbox")).toEqual([]);
  });

  it("shows the stamps: created, last changed and finalized", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    const stamps = screen.getByRole("group", { name: "Angelegt und zuletzt geändert" });
    expect(text(stamps)).toContain("01.03.2026, 08:30 von Erika Muster");
    expect(text(stamps)).toContain("01.03.2026, 08:55 von Erika Muster");
  });

  it("lists the history with the movement field labels and the events", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    const history = await screen.findByRole("heading", { level: 2, name: "Verlauf" });
    const section = history.closest("section")!;
    expect(await within(section).findByText("Angelegt")).toBeTruthy();
    expect(text(section)).toContain("Geändert");
    expect(text(section)).toContain("Abgeschlossen");
    expect(text(section)).toContain("Lieferant: Dekowelt");
    expect(text(section)).toContain("Artikel hinzugefügt: Stumpenkerze rot (Regal 12)");
  });

  it("shows the event Verworfen for a discarded draft in the history", async () => {
    serve({
      history: [
        { id: 2, event: "Deleted", occurredAt: at(2, 10, 0), by: "Erika Muster", changes: [] },
        { id: 1, event: "Created", occurredAt: at(2, 9, 0), by: "Erika Muster", changes: [] },
      ],
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    expect(await screen.findByText("Verworfen")).toBeTruthy();
  });

  it("offers Stornieren to people who may edit", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);

    expect(await screen.findByRole("button", { name: "Stornieren" })).toBeTruthy();
  });

  it("hides Stornieren for viewers", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, viewer);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    expect(screen.queryByRole("button", { name: "Stornieren" })).toBeNull();
  });

  it("hides Stornieren once reverted and links to the revert draft", async () => {
    serve({
      movement: delivery({
        revertedBy: {
          id: STORNO_DRAFT,
          type: "correction",
          status: "draft",
          createdAt: at(3, 7, 5),
        },
      }),
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    expect(screen.queryByRole("button", { name: "Stornieren" })).toBeNull();
    expect(screen.getByText("Storno in Vorbereitung")).toBeTruthy();
    expect(
      screen.getByRole("link", { name: "Korrektur vom 03.03.2026, 07:05" }).getAttribute("href"),
    ).toBe(`/start/lagerbewegungen/${STORNO_DRAFT}`);
  });

  it("shows the badge Abgeschlossen, Storniert once the revert is finalized", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    const heading = await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ });
    expect(text(heading)).toBe("Lieferung vom 01.03.2026, 08:30 Abgeschlossen");
    cleanup();

    // A revert draft in preparation leaves the movement "Abgeschlossen".
    serve({
      movement: delivery({
        revertedBy: {
          id: STORNO_DRAFT,
          type: "correction",
          status: "draft",
          createdAt: at(3, 7, 5),
        },
      }),
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    expect(
      text(await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ })),
    ).toContain("Abgeschlossen");
    cleanup();

    serve({
      movement: delivery({
        revertedBy: {
          id: STORNO_DRAFT,
          type: "correction",
          status: "finalized",
          createdAt: at(3, 7, 5),
        },
      }),
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    expect(text(await screen.findByRole("heading", { level: 1, name: /^Lieferung vom/ }))).toBe(
      "Lieferung vom 01.03.2026, 08:30 Storniert",
    );
    expect(screen.getByText("Storniert durch")).toBeTruthy();
  });

  it("names the original of a finalized revert under Storno zu", async () => {
    serve({
      movement: {
        ...delivery({
          id: REVERT,
          created: { at: at(2, 10, 15), by: "Erika Muster" },
          type: "correction",
          reason: {
            id: "00000000-0000-7000-8000-000000000004",
            name: "Storno",
            fixedKind: "reversal",
          },
          vendor: undefined,
          locations: undefined,
        }),
        lines: [],
        reverts: { id: DELIVERY, type: "delivery", status: "finalized", createdAt: at(1, 8, 30) },
      },
    });
    renderAt(`/start/lagerbewegungen/${REVERT}`, user);

    expect(
      await screen.findByRole("heading", { level: 1, name: /^Korrektur vom 02\.03\.2026, 10:15/ }),
    ).toBeTruthy();
    expect(screen.getByText("Storno zu")).toBeTruthy();
    expect(
      screen.getByRole("link", { name: "Lieferung vom 01.03.2026, 08:30" }).getAttribute("href"),
    ).toBe(`/start/lagerbewegungen/${DELIVERY}`);
    // A revert can itself be reverted (spec edge case), so the action stays.
    expect(screen.getByRole("button", { name: "Stornieren" })).toBeTruthy();
  });

  it("asks before the revert and opens the new draft", async () => {
    serve();
    const router = renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    await userEvent.click(screen.getByRole("button", { name: "Stornieren" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Lagerbewegung stornieren?" });
    expect(text(dialog)).toContain(
      "Es wird eine Korrektur mit dem Grund „Storno“ vorbereitet, die die Wirkung von Lieferung vom 01.03.2026, 08:30 auf den Bestand aufhebt. Sie können sie prüfen, bevor Sie sie abschließen.",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Storno vorbereiten" }));

    await waitFor(() =>
      expect(router.state.location.pathname).toBe(`/start/lagerbewegungen/${REVERT}`),
    );
    const post = fetchMock.mock.calls.find(
      ([, init]) => (init as RequestInit | undefined)?.method === "POST",
    );
    expect(post).toBeTruthy();
  });

  it("cancelling the confirmation sends nothing", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    await userEvent.click(screen.getByRole("button", { name: "Stornieren" }));
    await userEvent.click(await screen.findByRole("button", { name: "Abbrechen" }));

    expect(
      fetchMock.mock.calls.some(([, init]) => (init as RequestInit | undefined)?.method === "POST"),
    ).toBe(false);
  });

  it("alreadyReverted shows the existing revert with a link", async () => {
    serve({
      revert: json(409, {
        type: "about:blank",
        title: "Conflict",
        status: 409,
        code: "alreadyReverted",
        movement: { id: STORNO_DRAFT, type: "correction", status: "draft", createdAt: at(3, 7, 5) },
      }),
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });

    await userEvent.click(screen.getByRole("button", { name: "Stornieren" }));
    await userEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: "Storno vorbereiten",
      }),
    );

    expect(
      await screen.findByText(
        "Für diese Lagerbewegung gibt es bereits ein Storno (Korrektur vom 03.03.2026, 07:05).",
      ),
    ).toBeTruthy();
    expect(
      screen.getByRole("link", { name: "Korrektur vom 03.03.2026, 07:05" }).getAttribute("href"),
    ).toBe(`/start/lagerbewegungen/${STORNO_DRAFT}`);
  });

  it("has no axe violations", async () => {
    setViewport(true);
    serve();
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 08:30/ });
    await screen.findByText("Artikel hinzugefügt: Stumpenkerze rot (Regal 12)");

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
