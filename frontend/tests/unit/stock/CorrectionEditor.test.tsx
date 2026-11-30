import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt } from "../detailsTestUtils";
import { optionTextsOf } from "../selectHelpers";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Movement editor", "Dialogs" and "Messages"; spec US6, research R6,
// R9, R12):
//   - `/start/korrektur`: "Grund" lists the active Admin-created reasons only; without one: "Es gibt noch keinen
//     Bewegungsgrund für Korrekturen." (Admins get the link "Bewegungsgründe"). "Lagerort" sits next to the lookup.
//   - lines: "Artikel", "Lagerort", "Bestand", "Neuer Bestand", "Änderung"; typing one fills the other, the one typed last
//     is marked "eingegeben"; below zero "Der Bestand kann nicht unter 0 fallen (aktuell {n})."; a zero change "Bitte eine
//     Änderung eingeben."; a decimal asks "Kommazahl bestätigen".
//   - "Abschließen" is disabled while the draft has problems (no reason, no lines, a zero change, a new count below zero,
//     an unconfirmed decimal); the first problem is the hint it points to.
//   - finalize: "Korrektur abschließen?" with "{lines} Zeilen, Grund „{reason}“."; a 409 `stockChanged` opens "Bestand hat
//     sich geändert" with the recalculated change and "Trotzdem abschließen" (saves the recalculated lines, finalizes again).
// The texts are the German wording of the contract; the editor's keys are added with the editor (T079).

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d3";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const ALTLAGER = "00000000-0000-0000-0000-0000000000e3";
const EINKAUF = "00000000-0000-7000-8000-000000000001";
const BRUCH = "0195f6a0-0000-7000-8000-0000000000b1";
const ALT = "0195f6a0-0000-7000-8000-0000000000b2";
const SCHWUND = "0195f6a0-0000-7000-8000-0000000000b3";
const CANDLE = "0195f6a0-0000-7000-8000-0000000000a1";
const LINE_CANDLE = "0195f6a0-0000-7000-8000-0000000000f1";

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };

const locations = [
  { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
  { id: KELLER, name: "Keller", isActive: true, etag: '"l2"' },
  { id: ALTLAGER, name: "Altlager", isActive: false, etag: '"l3"' },
];

const reasons = [
  {
    id: EINKAUF,
    name: "Einkauf",
    isActive: true,
    fixedKind: "purchase",
    correctionDirection: "both",
    etag: '"r0"',
  },
  {
    id: BRUCH,
    name: "Bruch",
    isActive: true,
    fixedKind: null,
    correctionDirection: "both",
    etag: '"r1"',
  },
  {
    id: ALT,
    name: "Veraltet",
    isActive: false,
    fixedKind: null,
    correctionDirection: "both",
    etag: '"r2"',
  },
];

const restrictedReasons = (direction: "increase" | "decrease") => [
  ...reasons,
  {
    id: SCHWUND,
    name: "Schwund",
    isActive: true,
    fixedKind: null,
    correctionDirection: direction,
    etag: '"r3"',
  },
];

const article = { id: CANDLE, name: "Stumpenkerze rot", isActive: true };

/** A correction line: entered against `baseStock`, the change and how it was entered (`null`: nothing typed yet). */
const line = (
  id: string,
  change: number | null,
  enteredAs: "change" | "newCount" | null,
  baseStock: number,
) => ({
  id,
  article,
  articleName: article.name,
  location: { id: REGAL, name: "Regal", isActive: true },
  quantity: change,
  enteredAs,
  baseStock,
  available: baseStock,
});

/** A correction draft with its reason (`null`: none chosen yet). */
const correctionDraft = (
  lines: unknown[],
  reason: { id: string; name: string } | null = { id: BRUCH, name: "Bruch" },
) => ({
  id: MOVEMENT,
  type: "correction",
  status: "draft",
  reason: reason ? { ...reason, fixedKind: null } : null,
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
    "movementReasons.view",
  ] as CurrentUser["permissions"],
};

const manager: CurrentUser = {
  ...user,
  role: "Admin",
  permissions: [...user.permissions, "movementReasons.manage"] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

/** Fake server: lists, the reasons, a movement (`draft`), the lookup answer and the finalize answers in order (the last repeats). */
function serve(
  options: {
    draft?: ReturnType<typeof correctionDraft>;
    reasons?: unknown[];
    lookup?: unknown;
    finalize?: Array<{ status: number; body: unknown }>;
    save?: { status: number; body: unknown };
    /** The reasons the server returns after the first finalize call (a reason changed meanwhile). */
    reasonsAfterFinalize?: unknown[];
  } = {},
) {
  const finalizeAnswers = [...(options.finalize ?? [])];
  let finalized = false;
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, []));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === "/api/movement-reasons")
      return Promise.resolve(
        json(
          200,
          finalized && options.reasonsAfterFinalize
            ? options.reasonsAfterFinalize
            : (options.reasons ?? reasons),
        ),
      );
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
        json(201, correctionDraft([]), {
          ETag: '"d1"',
          Location: `/api/stock-movements/${MOVEMENT}`,
        }),
      );
    if (method === "PUT" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(
        options.save
          ? json(options.save.status, options.save.body)
          : json(200, options.draft ?? correctionDraft([]), { ETag: '"d2"' }),
      );
    if (method === "POST" && path === `/api/stock-movements/${MOVEMENT}/finalize`) {
      finalized = true;
      const answer = finalizeAnswers.length > 1 ? finalizeAnswers.shift()! : finalizeAnswers[0];
      return Promise.resolve(json(answer?.status ?? 200, answer?.body ?? {}));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const reasonSelect = () => screen.getByRole("combobox", { name: /^Grund/ });
const readsOf = (path: string) =>
  fetchMock.mock.calls.filter((call) => String(call[0]) === path).length;
const finalizeButton = () =>
  screen.getByRole("button", { name: "Abschließen" }) as HTMLButtonElement;
/** The hint the disabled "Abschließen" points to (`aria-describedby`). */
const finalizeHint = () => {
  const id = finalizeButton().getAttribute("aria-describedby");
  return id === null ? null : document.getElementById(id)?.textContent;
};
const locationSelect = () => screen.getByRole("combobox", { name: /^Lagerort/ });
const table = () => screen.getByRole("table", { name: "Artikel dieser Lagerbewegung" });
const candleRow = () => within(table()).getByRole("row", { name: /Stumpenkerze rot/ });
const newCount = () =>
  within(candleRow()).getByRole("spinbutton", { name: /Neuer Bestand/ }) as HTMLInputElement;
const change = () =>
  within(candleRow()).getByRole("spinbutton", { name: /Änderung/ }) as HTMLInputElement;

/** The save bodies sent so far (PUT), parsed. */
function savedBodies(): Array<{ lines: Array<Record<string, unknown>> }> {
  return fetchMock.mock.calls
    .filter(
      (call) => String(call[0]) === `/api/stock-movements/${MOVEMENT}` && call[1]?.method === "PUT",
    )
    .map((call) => JSON.parse(String(call[1]?.body)));
}

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Correction editor (US6)", () => {
  it("the reason offers the active Admin-created reasons only", async () => {
    serve({ draft: correctionDraft([], null) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    await waitFor(async () => expect(await optionTextsOf(reasonSelect())).toEqual(["Bruch"]));
  });

  it("without an active reason it says so; Admins get the link to the reasons", async () => {
    serve({
      reasons: reasons.filter((r) => r.fixedKind !== null),
      draft: correctionDraft([], null),
    });
    renderAt("/start/korrektur", manager);

    expect(
      await screen.findByText("Es gibt noch keinen Bewegungsgrund für Korrekturen."),
    ).toBeTruthy();
    expect(screen.getByRole("link", { name: "Bewegungsgründe" }).getAttribute("href")).toBe(
      "/admin/bewegungsgruende",
    );
  });

  it("the location sits next to the lookup and offers the active locations", async () => {
    serve();
    renderAt("/start/korrektur", user);

    await waitFor(async () => expect(await optionTextsOf(locationSelect())).toContain("Regal"));
    expect(await optionTextsOf(locationSelect())).not.toContain("Altlager");
  });

  it("the lines show Artikel, Lagerort, Bestand, Neuer Bestand and Änderung", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, null, null, 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    const headers = within(
      await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" }),
    )
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers).toEqual(
      expect.arrayContaining(["Artikel", "Lagerort", "Bestand", "Neuer Bestand", "Änderung"]),
    );
    expect(within(candleRow()).getByText("10")).toBeTruthy();
  });

  it("typing a new count fills the change and marks the new count as entered", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, null, null, 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.type(newCount(), "8");

    await waitFor(() => expect(change().value).toBe("−2"));
    expect(within(candleRow()).getByText("eingegeben")).toBeTruthy();
  });

  it("a reason the server does not allow says so at the reason field", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, null, null, 10)]),
      save: {
        status: 409,
        body: { status: 409, traceId: "t", errors: { reasonId: ["notAllowed"] } },
      },
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.type(change(), "3");

    expect(
      await screen.findByText("Dieser Grund kann für Korrekturen nicht gewählt werden."),
    ).toBeTruthy();
  });

  it("typing a change fills the new count", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, null, null, 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.type(change(), "3");

    await waitFor(() => expect(newCount().value).toBe("13"));
  });

  it("a new count below zero says what the stock is", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, -2, "change", 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.clear(change());
    await userEvent.type(change(), "-11");
    await userEvent.tab();

    expect(
      await screen.findByText("Der Bestand kann nicht unter 0 fallen (aktuell 10)."),
    ).toBeTruthy();
  });

  it("a change of 0 asks for a change", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, -2, "change", 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.clear(newCount());
    await userEvent.type(newCount(), "10");
    await userEvent.tab();

    expect(await screen.findByText("Bitte eine Änderung eingeben.")).toBeTruthy();
  });

  it("a decimal change asks for its confirmation", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, null, null, 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.type(change(), "2,5");
    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Bitte die Kommazahl bestätigen.");
    await userEvent.tab();

    const dialog = await screen.findByRole("alertdialog", { name: "Kommazahl bestätigen" });
    expect(dialog.textContent ?? "").toContain(
      "Soll für „Stumpenkerze rot“ die Menge 2,5 übernommen werden?",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Übernehmen" }));

    await waitFor(() => expect(finalizeButton().disabled).toBe(false));
  });

  it("Abschließen is disabled without a reason and says so", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, -2, "change", 10)], null) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Bitte Grund wählen.");
  });

  it("Abschließen is disabled for a new count below zero, and says what the stock is", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, -11, "change", 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Eine Korrektur darf den Bestand nicht unter 0 senken.");
    expect(screen.getByText("Der Bestand kann nicht unter 0 fallen (aktuell 10).")).toBeTruthy();
  });

  it("Abschließen is disabled for a change of 0", async () => {
    serve({ draft: correctionDraft([line(LINE_CANDLE, 0, "change", 10)]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Bitte mindestens eine Menge größer als 0 eingeben.");
  });

  it("the reason select shows the allowed direction next to a restricted reason", async () => {
    serve({ draft: correctionDraft([], null), reasons: restrictedReasons("decrease") });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    await waitFor(async () =>
      expect(await optionTextsOf(reasonSelect())).toEqual(["Bruch", "Schwund (−)"]),
    );
  });

  it("an increase against a decrease-only reason disables Abschließen and says so at the line", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, 3, "change", 10)], {
        id: SCHWUND,
        name: "Schwund",
      }),
      reasons: restrictedReasons("decrease"),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    const message = "Mit dem Grund „Schwund“ kann der Bestand nur verringert werden.";
    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe(message);
    expect(within(candleRow()).getByText(message)).toBeTruthy();
    expect(change().getAttribute("aria-invalid")).toBe("true");
  });

  it("a decrease against an increase-only reason is refused, a decrease with a decrease-only reason is fine", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, -2, "newCount", 10)], {
        id: SCHWUND,
        name: "Schwund",
      }),
      reasons: restrictedReasons("increase"),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe("Mit dem Grund „Schwund“ kann der Bestand nur erhöht werden.");
    expect(newCount().getAttribute("aria-invalid")).toBe("true");
  });

  it("a change in the allowed direction keeps Abschließen enabled", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, -2, "change", 10)], {
        id: SCHWUND,
        name: "Schwund",
      }),
      reasons: restrictedReasons("decrease"),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(finalizeButton().disabled).toBe(false);
  });

  it("a server refusal directionNotAllowed marks the lines it names", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, 3, "change", 10)]),
      finalize: [
        {
          status: 409,
          body: {
            status: 409,
            code: "directionNotAllowed",
            lineIds: [LINE_CANDLE],
            direction: "decrease",
          },
        },
      ],
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(finalizeButton());
    const confirm = await screen.findByRole("alertdialog", { name: "Korrektur abschließen?" });
    await userEvent.click(within(confirm).getByRole("button", { name: "Abschließen" }));

    expect(
      await within(candleRow()).findByText(
        "Mit dem Grund „Bruch“ kann der Bestand nur verringert werden.",
      ),
    ).toBeTruthy();
  });

  it("a refused direction reads the reasons again, so the client check matches the server", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, 3, "change", 10)]),
      // Bruch was changed to a decrease-only reason after the page had loaded.
      reasonsAfterFinalize: reasons.map((reason) =>
        reason.id === BRUCH ? { ...reason, correctionDirection: "decrease" } : reason,
      ),
      finalize: [
        {
          status: 409,
          body: {
            status: 409,
            code: "directionNotAllowed",
            lineIds: [LINE_CANDLE],
            direction: "decrease",
          },
        },
      ],
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });
    expect(readsOf("/api/movement-reasons")).toBe(1);
    expect(finalizeButton().disabled).toBe(false);

    await userEvent.click(finalizeButton());
    const confirm = await screen.findByRole("alertdialog", { name: "Korrektur abschließen?" });
    await userEvent.click(within(confirm).getByRole("button", { name: "Abschließen" }));

    const message = "Mit dem Grund „Bruch“ kann der Bestand nur verringert werden.";
    expect(await within(candleRow()).findByText(message)).toBeTruthy();
    await waitFor(() => expect(readsOf("/api/movement-reasons")).toBe(2));
    await waitFor(() => expect(reasonSelect().textContent).toContain("Bruch (−)"));
    // The client check now refuses the same change before the next save.
    expect(finalizeButton().disabled).toBe(true);
    expect(finalizeHint()).toBe(message);
  });

  it("the finalize dialog summarises the lines and the reason", async () => {
    serve({
      draft: correctionDraft([
        line(LINE_CANDLE, -2, "change", 10),
        line("0195f6a0-0000-7000-8000-0000000000f2", 3, "change", 4),
      ]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    expect(finalizeButton().disabled).toBe(false);
    expect(finalizeButton().getAttribute("aria-describedby")).toBeNull();
    await userEvent.click(finalizeButton());

    const dialog = await screen.findByRole("alertdialog", { name: "Korrektur abschließen?" });
    expect(dialog.textContent ?? "").toContain("2 Zeilen, Grund „Bruch“.");
  });

  it("a stock change since the entry lists the lines and finalizes again after the confirmation", async () => {
    serve({
      draft: correctionDraft([line(LINE_CANDLE, -2, "newCount", 10)]),
      finalize: [
        {
          status: 409,
          body: {
            code: "stockChanged",
            lines: [
              {
                lineId: LINE_CANDLE,
                articleId: CANDLE,
                locationId: REGAL,
                baseStock: 10,
                currentStock: 15,
              },
            ],
          },
        },
        { status: 200, body: { ...correctionDraft([]), status: "finalized" } },
      ],
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.click(screen.getByRole("button", { name: "Abschließen" }));
    const confirm = await screen.findByRole("alertdialog", { name: "Korrektur abschließen?" });
    await userEvent.click(within(confirm).getByRole("button", { name: "Abschließen" }));

    const refusal = await screen.findByRole("alertdialog", { name: "Bestand hat sich geändert" });
    expect(refusal.textContent ?? "").toContain(
      "„Stumpenkerze rot“ in Regal: Bestand war 10, ist jetzt 15; Änderung neu berechnet auf −7.",
    );

    await userEvent.click(within(refusal).getByRole("button", { name: "Trotzdem abschließen" }));

    await waitFor(() => {
      const finalizes = fetchMock.mock.calls.filter((call) =>
        String(call[0]).endsWith("/finalize"),
      );
      expect(finalizes).toHaveLength(2);
    });
    const recalculated = savedBodies().at(-1)!.lines[0]!;
    expect(recalculated.quantity).toBe(-7);
    expect(recalculated.baseStock).toBe(15);
    expect(recalculated.enteredAs).toBe("newCount");
  });

  it("has no accessibility violations on a new correction", async () => {
    serve();
    renderAt("/start/korrektur", user);
    await waitFor(() => expect(reasonSelect().getAttribute("aria-disabled")).not.toBe("true"));

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
