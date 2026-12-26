import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { chooseOption } from "../selectHelpers";
import { admin, json, renderAt } from "../detailsTestUtils";

// Contract (specs/005-stockkeeping/change-plan.md C11, C12; contracts/ui-routes.md "Movement editor"):
//   - while a draft has lines, the delivery's vendor, the transfer's Von and Nach and the correction's reason and location are
//     disabled with a hint ("Der Lieferant kann nicht geändert werden, solange Artikel erfasst sind." and "Kann nicht geändert
//     werden, solange Artikel erfasst sind."); removing the last line unlocks them. The delivery's locations stay changeable.
//   - the lookup stays disabled until the header is complete (a correction needs reason and location).
//   - a refused save `vendorMismatch` marks the lines ("Gehört nicht zum Lieferanten {vendor}."), keeps "Abschließen" disabled
//     and is neither a save failure nor retried; `headerLocked` shows the stored draft; a refused finalize `vendorMismatch`
//     marks the lines too; `articleInactive` (C13) does the same with "Artikel deaktiviert – bitte entfernen.".

const DELIVERY = "0195f6a0-0000-7000-8000-0000000000d1";
const TRANSFER = "0195f6a0-0000-7000-8000-0000000000d2";
const CORRECTION = "0195f6a0-0000-7000-8000-0000000000d3";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const BRUCH = "00000000-0000-7000-8000-0000000000c1";
const CANDLE = "0195f6a0-0000-7000-8000-0000000000a1";
const LINE = "0195f6a0-0000-7000-8000-0000000000f1";
const LOCKED = "Kann nicht geändert werden, solange Artikel erfasst sind.";
const VENDOR_LOCKED = "Der Lieferant kann nicht geändert werden, solange Artikel erfasst sind.";

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };
const candle = { id: CANDLE, name: "Stumpenkerze rot", isActive: true };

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
const reasons = [
  {
    id: BRUCH,
    name: "Bruch",
    isActive: true,
    fixedKind: null,
    correctionDirection: "both",
    etag: '"r1"',
  },
];

const common = { status: "draft", created: stamp, lastChanged: stamp, etag: '"d1"' };

const delivery = (withLine: boolean) => ({
  ...common,
  id: DELIVERY,
  type: "delivery",
  reason: { id: "r", name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: [{ id: REGAL, name: "Regal", isActive: true }],
  lines: withLine
    ? [
        {
          id: LINE,
          article: candle,
          articleName: candle.name,
          counts: [{ locationId: REGAL, quantity: 2 }],
          available: null,
        },
      ]
    : [],
});

const transfer = (withLine: boolean) => ({
  ...common,
  id: TRANSFER,
  type: "transfer",
  reason: { id: "t", name: "Umlagerung", fixedKind: "transfer" },
  vendor: null,
  locations: null,
  sourceLocation: { id: KELLER, name: "Keller", isActive: true },
  destinationLocation: { id: REGAL, name: "Regal", isActive: true },
  lines: withLine
    ? [
        {
          id: LINE,
          article: candle,
          articleName: candle.name,
          location: null,
          quantity: 1,
          enteredAs: null,
          baseStock: null,
          available: 5,
        },
      ]
    : [],
});

const correction = (withLine: boolean, location: boolean = withLine) => ({
  ...common,
  id: CORRECTION,
  type: "correction",
  reason: { id: BRUCH, name: "Bruch", fixedKind: null },
  vendor: null,
  locations: null,
  lines: withLine
    ? [
        {
          id: LINE,
          article: candle,
          articleName: candle.name,
          location: location ? { id: REGAL, name: "Regal", isActive: true } : null,
          quantity: 1,
          enteredAs: "change",
          baseStock: 5,
          available: 5,
        },
      ]
    : [],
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
    "movementReasons.view",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

interface Answer {
  status: number;
  body: unknown;
}

/** Fake server: the lists, one movement, and the answers of saving and finalizing (the last one repeats). */
function serve<T extends { id: string }>(
  movement: T,
  options: { save?: Answer; finalize?: Answer } = {},
) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    const own = `/api/stock-movements/${movement.id}`;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === "/api/movement-reasons")
      return Promise.resolve(json(200, reasons));
    if (method === "GET" && path === "/api/stock-movements/open-count")
      return Promise.resolve(json(200, { count: 0 }));
    if (method === "GET" && path === own)
      return Promise.resolve(json(200, movement, { ETag: '"d1"' }));
    if (method === "PUT" && path === own)
      return Promise.resolve(
        options.save
          ? json(options.save.status, options.save.body)
          : json(200, movement, { ETag: '"d2"' }),
      );
    if (method === "POST" && path === `${own}/finalize` && options.finalize)
      return Promise.resolve(json(options.finalize.status, options.finalize.body));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const combobox = (name: RegExp) => screen.getByRole("combobox", { name });
const finalizeButton = () =>
  screen.getByRole("button", { name: "Abschließen" }) as HTMLButtonElement;
const lookupField = () =>
  screen.getByRole("textbox", {
    name: "Artikel suchen (EAN, Herstellerartikelnummer oder Name)",
  }) as HTMLInputElement;
const isDisabled = (element: HTMLElement) => element.getAttribute("aria-disabled") === "true";
/** The hint a field points to with `aria-describedby`. */
const hintsOf = (element: HTMLElement) =>
  (element.getAttribute("aria-describedby") ?? "")
    .split(" ")
    .map((id) => document.getElementById(id)?.textContent);
const puts = () => fetchMock.mock.calls.filter((call) => call[1]?.method === "PUT");
const removeCandle = () => screen.getByRole("button", { name: "Stumpenkerze rot entfernen" });

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Delivery: vendor locked while articles are listed (C11)", () => {
  it("disables the vendor with its hint; the locations stay changeable", async () => {
    serve(delivery(true));
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(isDisabled(combobox(/^Lieferant/))).toBe(true);
    expect(hintsOf(combobox(/^Lieferant/))).toContain(VENDOR_LOCKED);
    expect((screen.getByRole("checkbox", { name: "Keller" }) as HTMLInputElement).disabled).toBe(
      false,
    );
  });

  it("unlocks the vendor once the last line is removed", async () => {
    serve(delivery(true));
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(removeCandle());

    await waitFor(() => expect(isDisabled(combobox(/^Lieferant/))).toBe(false));
    expect(screen.queryByText(VENDOR_LOCKED)).toBeNull();
    await chooseOption(combobox(/^Lieferant/), "Dekowelt");
  });

  it("has no hint and an enabled vendor without lines", async () => {
    serve(delivery(false));
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await waitFor(() => expect(combobox(/^Lieferant/)).toBeTruthy());

    expect(isDisabled(combobox(/^Lieferant/))).toBe(false);
    expect(screen.queryByText(VENDOR_LOCKED)).toBeNull();
  });

  it("a refused save vendorMismatch marks the line, keeps Abschließen disabled and neither fails nor retries", async () => {
    serve(delivery(true), {
      save: { status: 409, body: { status: 409, code: "vendorMismatch", lineIds: [LINE] } },
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(screen.getByRole("checkbox", { name: "Keller" }));

    const row = () => within(screen.getByRole("table")).getByRole("row", { name: /Stumpenkerze/ });
    expect(
      await within(row()).findByText(
        "Gehört nicht zum Lieferanten Dekowelt.",
        {},
        { timeout: 3000 },
      ),
    ).toBeTruthy();
    expect(finalizeButton().disabled).toBe(true);
    expect(screen.queryByText("Nicht gespeichert")).toBeNull();
    expect(screen.queryByRole("button", { name: "Erneut versuchen" })).toBeNull();
    await new Promise((resolve) => setTimeout(resolve, 1800));
    expect(puts()).toHaveLength(1);

    // Removing the line clears the mark and is saved again.
    await userEvent.click(removeCandle());
    await waitFor(() =>
      expect(screen.queryByText("Gehört nicht zum Lieferanten Dekowelt.")).toBeNull(),
    );
    await waitFor(() => expect(puts()).toHaveLength(2), { timeout: 3000 });
  });

  it("a refused finalize vendorMismatch marks the line", async () => {
    serve(delivery(true), {
      finalize: { status: 409, body: { status: 409, code: "vendorMismatch", lineIds: [LINE] } },
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(finalizeButton());
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Abschließen" }));

    expect(await screen.findByText("Gehört nicht zum Lieferanten Dekowelt.")).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(finalizeButton().disabled).toBe(true);
  });

  it("a refused save articleInactive marks the line, keeps Abschließen disabled and does not retry", async () => {
    serve(delivery(true), {
      save: { status: 409, body: { status: 409, code: "articleInactive", lineIds: [LINE] } },
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(screen.getByRole("checkbox", { name: "Keller" }));

    const row = () => within(screen.getByRole("table")).getByRole("row", { name: /Stumpenkerze/ });
    expect(
      await within(row()).findByText(
        "Artikel deaktiviert – bitte entfernen.",
        {},
        { timeout: 3000 },
      ),
    ).toBeTruthy();
    expect(finalizeButton().disabled).toBe(true);
    expect(screen.queryByRole("button", { name: "Erneut versuchen" })).toBeNull();
    await new Promise((resolve) => setTimeout(resolve, 1800));
    expect(puts()).toHaveLength(1);
  });

  it("a refused save commissionArticle marks the line with the reason and does not retry (US4, FR-016)", async () => {
    serve(delivery(true), {
      save: { status: 409, body: { status: 409, code: "commissionArticle", lineIds: [LINE] } },
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(screen.getByRole("checkbox", { name: "Keller" }));

    const row = () => within(screen.getByRole("table")).getByRole("row", { name: /Stumpenkerze/ });
    expect(
      await within(row()).findByText(
        "„Stumpenkerze rot“ ist Kommissionsware und hat keinen Bestand.",
        {},
        { timeout: 3000 },
      ),
    ).toBeTruthy();
    expect(finalizeButton().disabled).toBe(true);
    await new Promise((resolve) => setTimeout(resolve, 1800));
    expect(puts()).toHaveLength(1);
  });

  it("a refused finalize articleInactive marks the line", async () => {
    serve(delivery(true), {
      finalize: { status: 409, body: { status: 409, code: "articleInactive", lineIds: [LINE] } },
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(finalizeButton());
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Abschließen" }));

    expect(await screen.findByText("Artikel deaktiviert – bitte entfernen.")).toBeTruthy();
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(finalizeButton().disabled).toBe(true);
  });

  it("a refused save headerLocked shows the stored draft with a message", async () => {
    serve(delivery(true), {
      save: {
        status: 409,
        body: { status: 409, code: "headerLocked", fields: ["sourceLocationId"] },
      },
    });
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });
    const reads = () =>
      fetchMock.mock.calls.filter(
        (call) => String(call[0]) === `/api/stock-movements/${DELIVERY}` && !call[1]?.method,
      ).length;
    const before = reads();

    await userEvent.click(screen.getByRole("checkbox", { name: "Keller" }));

    expect(
      await screen.findByText(
        /Die Angaben oben können nicht mehr geändert werden/,
        {},
        { timeout: 3000 },
      ),
    ).toBeTruthy();
    await waitFor(() => expect(reads()).toBeGreaterThan(before));
    expect(screen.queryByText("Nicht gespeichert")).toBeNull();
  });
});

describe("Header stays locked until the empty draft is stored (C12)", () => {
  /** Like `serve`, but the saves wait until the test answers them. */
  function serveHeld(movement: { id: string }) {
    serve(movement);
    const base = fetchMock.getMockImplementation() as (url: string, init?: RequestInit) => unknown;
    const held: Array<{ release: (ok: boolean) => void }> = [];
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "PUT") {
        return new Promise<Response>((resolve) => {
          held.push({
            release: (ok) =>
              resolve(
                ok
                  ? json(200, { ...movement, lines: [] }, { ETag: '"d2"' })
                  : new Response(null, { status: 500 }),
              ),
          });
        });
      }
      return base(url, init);
    });
    return held;
  }

  it("sends the save at once and unlocks only after it resolved", async () => {
    const held = serveHeld(transfer(true));
    renderAt(`/start/lagerbewegungen/${TRANSFER}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(removeCandle());

    // Sent without the 700 ms debounce.
    await waitFor(() => expect(held).toHaveLength(1), { timeout: 300 });
    expect(isDisabled(combobox(/^Von/))).toBe(true);
    expect(isDisabled(combobox(/^Nach/))).toBe(true);
    expect(screen.getAllByText(LOCKED).length).toBeGreaterThan(0);

    held[0]!.release(true);
    await waitFor(() => expect(isDisabled(combobox(/^Von/))).toBe(false));
    expect(isDisabled(combobox(/^Nach/))).toBe(false);
    expect(screen.queryByText(LOCKED)).toBeNull();
  });

  it("keeps the vendor locked when the save fails", async () => {
    const held = serveHeld(delivery(true));
    renderAt(`/start/lagerbewegungen/${DELIVERY}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(removeCandle());
    await waitFor(() => expect(held).toHaveLength(1), { timeout: 300 });
    held[0]!.release(false);

    expect(await screen.findByText("Nicht gespeichert")).toBeTruthy();
    expect(isDisabled(combobox(/^Lieferant/))).toBe(true);
  });
});

describe("Transfer: Von and Nach locked while articles are listed (C12)", () => {
  it("disables both with the hint, and unlocks them after removing the last line", async () => {
    serve(transfer(true));
    renderAt(`/start/lagerbewegungen/${TRANSFER}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(isDisabled(combobox(/^Von/))).toBe(true);
    expect(isDisabled(combobox(/^Nach/))).toBe(true);
    expect(hintsOf(combobox(/^Von/))).toContain(LOCKED);
    expect(hintsOf(combobox(/^Nach/))).toContain(LOCKED);

    await userEvent.click(removeCandle());

    await waitFor(() => expect(isDisabled(combobox(/^Von/))).toBe(false));
    expect(isDisabled(combobox(/^Nach/))).toBe(false);
    expect(screen.queryByText(LOCKED)).toBeNull();
  });

  it("keeps the lookup disabled until both locations are chosen", async () => {
    serve({ ...transfer(false), destinationLocation: null });
    renderAt(`/start/lagerbewegungen/${TRANSFER}`, user);
    await waitFor(() => expect(combobox(/^Von/)).toBeTruthy());

    expect(lookupField().disabled).toBe(true);
    expect(screen.getByText("Bitte zuerst beide Lagerorte wählen.")).toBeTruthy();

    await chooseOption(combobox(/^Nach/), "Regal");
    await waitFor(() => expect(lookupField().disabled).toBe(false));
  });
});

describe("Correction: reason and location locked while articles are listed (C12)", () => {
  it("disables both with the hint, shows the lines' location, and unlocks them after removing the last line", async () => {
    serve(correction(true));
    renderAt(`/start/lagerbewegungen/${CORRECTION}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(isDisabled(combobox(/^Grund/))).toBe(true);
    expect(isDisabled(combobox(/^Lagerort/))).toBe(true);
    expect(combobox(/^Lagerort/).textContent).toContain("Regal");
    expect(hintsOf(combobox(/^Grund/))).toContain(LOCKED);
    expect(hintsOf(combobox(/^Lagerort/))).toContain(LOCKED);

    await userEvent.click(removeCandle());

    await waitFor(() => expect(isDisabled(combobox(/^Grund/))).toBe(false));
    expect(isDisabled(combobox(/^Lagerort/))).toBe(false);
    expect(screen.queryByText(LOCKED)).toBeNull();
  });

  it("keeps the lookup disabled until reason and location are chosen", async () => {
    serve(correction(false));
    renderAt(`/start/lagerbewegungen/${CORRECTION}`, user);
    await waitFor(() => expect(combobox(/^Lagerort/)).toBeTruthy());

    // The reason is chosen, the location is not.
    expect(lookupField().disabled).toBe(true);
    expect(screen.getByText("Bitte zuerst Grund und Lagerort wählen.")).toBeTruthy();

    await chooseOption(combobox(/^Lagerort/), "Regal");
    await waitFor(() => expect(lookupField().disabled).toBe(false));
  });

  it("keeps the lookup disabled with a location but without a reason", async () => {
    serve({ ...correction(false), reason: null });
    renderAt("/start/korrektur", user);
    await waitFor(() => expect(combobox(/^Grund/)).toBeTruthy());

    await chooseOption(combobox(/^Lagerort/), "Regal");
    expect(lookupField().disabled).toBe(true);

    await chooseOption(combobox(/^Grund/), "Bruch");
    await waitFor(() => expect(lookupField().disabled).toBe(false));
  });
});
