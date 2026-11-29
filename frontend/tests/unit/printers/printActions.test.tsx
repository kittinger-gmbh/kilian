import { act, cleanup, renderHook, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { usePrintAvailability } from "../../../src/sections/printers/usePrintAvailability";
import type { Printer } from "../../../src/sections/printers/types";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { AuthWrapper } from "../labels/labelTestUtils";
import { CANDLE, CANDLE_EAN } from "../stock/lookupFixtures";

// Contract (specs/011-printer-selection/contracts/ui-routes.md, "Print actions (changed)"; tasks.md T063; FR-020a, R8):
//   - no label printer: every print action is disabled with "Kein Etikettendrucker eingerichtet.";
//   - none available: "Kein Etikettendrucker verbunden." (details actions, delivery lines, "Alle Etiketten drucken");
//   - quick print ("Etiketten für Liefermenge drucken"): accessible name and tooltip "{n} Etiketten auf „{default}“ drucken
//     für „{article}“"; disabled with "Standarddrucker „{name}“ {status}." while the default is unavailable, while
//     "Etiketten drucken…" stays enabled; it sends the default's id from the last poll;
//   - usePrintAvailability polls GET /api/printers every 30 s while the tab is visible.

const LADEN = "0195f6a0-0000-7000-8000-0000000000c1";
const KELLER = "0195f6a0-0000-7000-8000-0000000000c2";

const printer = (over: Partial<Printer>): Printer => ({
  id: LADEN,
  name: "Laden",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
  ...over,
});

const DEFAULT_READY = printer({});
const KELLER_READY = printer({ id: KELLER, name: "Lager Keller", isDefault: false });
const DEFAULT_OFF = printer({ status: "switchedOff", available: false });

const NO_PRINTER = "Kein Etikettendrucker eingerichtet.";
const NONE_CONNECTED = "Kein Etikettendrucker verbunden.";

const fetchMock = vi.fn();
const pollCalls = () => fetchMock.mock.calls.filter(([url]) => url === "/api/printers");

function setVisibility(state: "visible" | "hidden") {
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state });
  document.dispatchEvent(new Event("visibilitychange"));
}

describe("usePrintAvailability", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    fetchMock.mockReset();
    setVisibility("visible");
  });

  const settle = () => act(async () => vi.advanceTimersByTimeAsync(0));
  const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));

  function serve(printers: Printer[]) {
    fetchMock.mockImplementation(async (url: string) =>
      url === "/api/printers" ? json(200, printers) : new Response(null, { status: 404 }),
    );
  }

  it("reports no label printer with the hint 'Kein Etikettendrucker eingerichtet.'", async () => {
    serve([]);
    const { result } = renderHook(() => usePrintAvailability(), { wrapper: AuthWrapper });
    await settle();

    expect(result.current.hasLabelPrinter).toBe(false);
    expect(result.current.anyAvailable).toBe(false);
    expect(result.current.hint).toBe(NO_PRINTER);
  });

  it("reports none available with the hint 'Kein Etikettendrucker verbunden.'", async () => {
    serve([DEFAULT_OFF]);
    const { result } = renderHook(() => usePrintAvailability(), { wrapper: AuthWrapper });
    await settle();

    expect(result.current.hasLabelPrinter).toBe(true);
    expect(result.current.anyAvailable).toBe(false);
    expect(result.current.defaultAvailable).toBe(false);
    expect(result.current.hint).toBe(NONE_CONNECTED);
  });

  it("keeps the other printers usable when only the default is unavailable and names it", async () => {
    serve([DEFAULT_OFF, KELLER_READY]);
    const { result } = renderHook(() => usePrintAvailability(), { wrapper: AuthWrapper });
    await settle();

    expect(result.current.anyAvailable).toBe(true);
    expect(result.current.hint).toBeNull();
    expect(result.current.defaultPrinter?.id).toBe(LADEN);
    expect(result.current.defaultAvailable).toBe(false);
    expect(result.current.defaultHint).toBe("Standarddrucker „Laden“ ausgeschaltet.");
  });

  it("has no hint and an available default when the default is ready", async () => {
    serve([DEFAULT_READY, KELLER_READY]);
    const { result } = renderHook(() => usePrintAvailability(), { wrapper: AuthWrapper });
    await settle();

    expect(result.current.defaultAvailable).toBe(true);
    expect(result.current.hint).toBeNull();
    expect(result.current.defaultHint).toBeNull();
  });

  it("polls every 30 s while the tab is visible and not while it is hidden", async () => {
    serve([DEFAULT_READY]);
    renderHook(() => usePrintAvailability(), { wrapper: AuthWrapper });
    await settle();
    expect(pollCalls()).toHaveLength(1);

    await tick(29_000);
    expect(pollCalls()).toHaveLength(1);
    await tick(1_000);
    expect(pollCalls()).toHaveLength(2);

    setVisibility("hidden");
    await tick(60_000);
    expect(pollCalls()).toHaveLength(2);
  });
});

// The delivery editor's quick print (MovementLines) with the printers of the last poll.

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER_LOCATION = "00000000-0000-0000-0000-0000000000e2";
const EINKAUF = "00000000-0000-7000-8000-000000000001";
const LINE_CANDLE = "0195f6a0-0000-7000-8000-0000000000f1";
const CANDLE_NAME = "Stumpenkerze rot";
const FIRST = `Etiketten drucken für „${CANDLE_NAME}“`;
const QUICK = `2 Etiketten auf „Laden“ drucken für „${CANDLE_NAME}“`;
const stamp = { at: at(1, 9, 0), by: "Erika Muster" };

const delivery = {
  id: MOVEMENT,
  type: "delivery",
  status: "draft",
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: [
    { id: REGAL, name: "Regal", isActive: true },
    { id: KELLER_LOCATION, name: "Keller", isActive: true },
  ],
  lines: [
    {
      id: LINE_CANDLE,
      article: {
        id: CANDLE.id,
        name: CANDLE_NAME,
        isActive: true,
        mainEan: CANDLE_EAN,
      },
      articleName: CANDLE_NAME,
      counts: [
        { locationId: REGAL, quantity: 1 },
        { locationId: KELLER_LOCATION, quantity: 1 },
      ],
      available: null,
    },
  ],
  created: stamp,
  lastChanged: stamp,
  etag: '"d1"',
};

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

interface EditorServe {
  printers: Printer[];
  print?: (init: RequestInit) => Response;
}

function serveEditor({ printers, print }: EditorServe) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, []));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(
        json(200, [
          { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
          { id: KELLER_LOCATION, name: "Keller", isActive: true, etag: '"l2"' },
        ]),
      );
    if (method === "GET" && path === "/api/movement-reasons") return Promise.resolve(json(200, []));
    if (method === "GET" && path === "/api/stock-movements/open-count")
      return Promise.resolve(json(200, { count: 0 }));
    if (method === "GET" && path === "/api/printers") return Promise.resolve(json(200, printers));
    if (method === "GET" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, delivery, { ETag: '"d1"' }));
    if (method === "POST" && path === "/api/label-prints")
      return Promise.resolve(
        print ? print(init ?? {}) : json(200, { outcome: "sent", articleCount: 1, labelCount: 2 }),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const printBodies = () =>
  fetchMock.mock.calls
    .filter(([url]) => url === "/api/label-prints")
    .map(([, init]) => JSON.parse(String((init as RequestInit).body)));

async function openEditor(printers: Printer[], print?: EditorServe["print"]) {
  serveEditor({ printers, print });
  renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
  await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });
}

const quickButton = (name: string) => screen.getByRole("button", { name }) as HTMLButtonElement;
const isDisabled = (element: HTMLElement) =>
  (element as HTMLButtonElement).disabled || element.getAttribute("aria-disabled") === "true";

describe("Quick print in the delivery editor", () => {
  beforeEach(() => {
    setViewport(false);
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("names the default printer and the article, and sends the default's id", async () => {
    await openEditor([DEFAULT_READY, KELLER_READY]);
    const button = await screen.findByRole("button", { name: QUICK });
    expect(button.getAttribute("title")).toBe(QUICK);
    // Enabled only once the printers poll has answered.
    await waitFor(() => expect(isDisabled(button)).toBe(false));

    await userEvent.click(button);

    await vi.waitFor(() => expect(printBodies()).toHaveLength(1));
    expect(printBodies()[0]).toMatchObject({
      printerId: LADEN,
      items: [{ articleId: CANDLE.id, count: 2 }],
    });
  });

  it("disables the quick print with the default's status while 'Etiketten drucken…' stays enabled", async () => {
    await openEditor([DEFAULT_OFF, KELLER_READY]);
    const button = await screen.findByRole("button", { name: QUICK });

    // The status comes from the printers poll: wait for it before checking the state.
    await waitFor(() =>
      expect(button.getAttribute("title")).toBe("Standarddrucker „Laden“ ausgeschaltet."),
    );
    expect(isDisabled(button)).toBe(true);
    expect(isDisabled(quickButton(FIRST))).toBe(false);
  });

  it("disables every print action with the hint when no label printer is set up", async () => {
    await openEditor([]);
    const first = await screen.findByRole("button", { name: FIRST });

    await waitFor(() => expect(first.getAttribute("title")).toBe(NO_PRINTER));
    expect(isDisabled(first)).toBe(true);
    const quick = quickButton(`2 Etiketten für Liefermenge drucken für „${CANDLE_NAME}“`);
    expect(isDisabled(quick)).toBe(true);
    expect(quick.getAttribute("title")).toBe(NO_PRINTER);
  });

  it("disables every print action with 'Kein Etikettendrucker verbunden.' when none is available", async () => {
    await openEditor([DEFAULT_OFF]);
    const first = await screen.findByRole("button", { name: FIRST });

    await waitFor(() => expect(first.getAttribute("title")).toBe(NONE_CONNECTED));
    expect(isDisabled(first)).toBe(true);
  });
});
