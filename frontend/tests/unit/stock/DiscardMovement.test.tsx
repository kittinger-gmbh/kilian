import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Movement editor" → "Dialogs" → "Discard", and the draft
// stamp line of layout item 1; tasks T056):
//   - "Verwerfen" in the action bar (only once saved) opens "Lagerbewegung verwerfen?" with the body
//     "{Titel} mit {lines} Artikeln wird gelöscht. Der Bestand ändert sich nicht." and the red "Verwerfen".
//   - the confirmation sends DELETE with the ETag; success navigates to the list with the message
//     "{Titel} wurde verworfen.".
//   - drafts show "Begonnen von {by} am {date}, zuletzt geändert von {by} am {date}" under the heading.

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const CANDLE = "0195f6a0-0000-7000-8000-0000000000a1";
const LINE_CANDLE = "0195f6a0-0000-7000-8000-0000000000f1";

const created = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };
const changed = { at: new Date(2026, 2, 2, 14, 30).toISOString(), by: "Max Mustermann" };

const draft = (lineCount: number) => ({
  id: MOVEMENT,
  type: "delivery",
  status: "draft",
  reason: { id: "00000000-0000-7000-8000-000000000001", name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: [{ id: REGAL, name: "Regal", isActive: true }],
  lines: Array.from({ length: lineCount }, (_, index) => ({
    id: index === 0 ? LINE_CANDLE : `0195f6a0-0000-7000-8000-00000000f${index + 1}`,
    article: { id: CANDLE, name: "Stumpenkerze rot", isActive: true },
    articleName: "Stumpenkerze rot",
    counts: [{ locationId: REGAL, quantity: 2 }],
    available: null,
  })),
  created,
  lastChanged: changed,
  etag: '"d1"',
});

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
const locations = [{ id: REGAL, name: "Regal", isActive: true, etag: '"l1"' }];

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

function serve(lineCount = 1) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, draft(lineCount), { ETag: '"d1"' }));
    if (method === "DELETE" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(new Response(null, { status: 204 }));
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

describe("Discarding a draft (US3)", () => {
  it("shows who started and who changed the draft", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    expect(
      await screen.findByText(
        "Begonnen von Erika Muster am 01.03.2026, zuletzt geändert von Max Mustermann am 02.03.2026",
      ),
    ).toBeTruthy();
  });

  it("asks for confirmation with the title and the line count, and names that stock does not change", async () => {
    serve(3);
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");

    await userEvent.click(screen.getByRole("button", { name: "Verwerfen" }));

    const dialog = await screen.findByRole("alertdialog", { name: "Lagerbewegung verwerfen?" });
    expect(dialog.textContent ?? "").toContain(
      "Lieferung vom 01.03.2026, 09:00 mit 3 Artikeln wird gelöscht. Der Bestand ändert sich nicht.",
    );
    expect(within(dialog).getByRole("button", { name: "Verwerfen" })).toBeTruthy();
  });

  it("uses the singular for one article", async () => {
    serve(1);
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");

    await userEvent.click(screen.getByRole("button", { name: "Verwerfen" }));

    const dialog = await screen.findByRole("alertdialog", { name: "Lagerbewegung verwerfen?" });
    expect(dialog.textContent ?? "").toContain("mit 1 Artikel wird gelöscht.");
  });

  it("names the draft by type and creation time in the title and shows the badge Offen", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    const heading = await screen.findByRole("heading", {
      level: 1,
      name: /^Lieferung vom 01\.03\.2026, 09:00/,
    });
    expect(text(heading)).toBe("Lieferung vom 01.03.2026, 09:00 Offen");
    await waitFor(() => expect(document.title).toBe("Lieferung vom 01.03.2026, 09:00 – KILIAN"));
  });

  it("shows no badge before the first save", async () => {
    serve();
    renderAt("/start/lieferung", user);

    const heading = await screen.findByRole("heading", { level: 1, name: "Lieferung erfassen" });
    expect(text(heading)).toBe("Lieferung erfassen");
  });

  it("finalizing names the movement by type and creation time and shows the badge Abgeschlossen", async () => {
    serve();
    const base = fetchMock.getMockImplementation() as (
      url: string,
      init?: RequestInit,
    ) => Promise<Response>;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "POST" && url === `/api/stock-movements/${MOVEMENT}/finalize`
        ? Promise.resolve(
            json(
              200,
              {
                ...draft(1),
                status: "finalized",
                finalized: { at: changed.at, by: changed.by },
                etag: '"d2"',
              },
              { ETag: '"d2"' },
            ),
          )
        : base(url, init),
    );
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Lieferung vom 01\.03\.2026, 09:00/ });

    await userEvent.click(screen.getByRole("button", { name: "Abschließen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Lieferung abschließen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Abschließen" }));

    expect(
      await screen.findByText("Lieferung vom 01.03.2026, 09:00 wurde abgeschlossen."),
    ).toBeTruthy();
    await waitFor(() =>
      expect(text(screen.getByRole("heading", { level: 1 }))).toBe(
        "Lieferung vom 01.03.2026, 09:00 Abgeschlossen",
      ),
    );
  });

  it("cancelling keeps the draft and sends nothing", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");

    await userEvent.click(screen.getByRole("button", { name: "Verwerfen" }));
    await userEvent.click(await screen.findByRole("button", { name: "Abbrechen" }));

    expect(
      fetchMock.mock.calls.some(
        ([, init]) => (init as RequestInit | undefined)?.method === "DELETE",
      ),
    ).toBe(false);
  });

  it("confirming sends DELETE with the ETag, then goes to the list with the success message", async () => {
    serve();
    const router = renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");

    await userEvent.click(screen.getByRole("button", { name: "Verwerfen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Lagerbewegung verwerfen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Verwerfen" }));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/lagerbewegungen"));
    const deleteCall = fetchMock.mock.calls.find(
      ([, init]) => (init as RequestInit | undefined)?.method === "DELETE",
    );
    expect(deleteCall).toBeTruthy();
    expect(((deleteCall?.[1] as RequestInit).headers as Record<string, string>)["If-Match"]).toBe(
      '"d1"',
    );
    expect(router.state.location.state).toEqual({
      statusMessage: { tone: "success", text: "Lieferung vom 01.03.2026, 09:00 wurde verworfen." },
    });
  });

  it("the draft page has no axe violations", async () => {
    serve();
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");

    expect((await axe(document.body)).violations).toEqual([]);
  });
  it("a stale discard (412) shows the current state with the warning and does not leave the page", async () => {
    serve();
    overrideDelete(() =>
      Promise.resolve(json(412, { ...draft(2), etag: '"d2"' }, { ETag: '"d2"' })),
    );
    const router = renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");

    await userEvent.click(screen.getByRole("button", { name: "Verwerfen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Lagerbewegung verwerfen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Verwerfen" }));

    expect(
      await screen.findByText(
        "Diese Lagerbewegung wurde inzwischen von Max Mustermann geändert. Der aktuelle Stand wird angezeigt.",
      ),
    ).toBeTruthy();
    expect(router.state.location.pathname).toBe(`/start/lagerbewegungen/${MOVEMENT}`);
  });

  it("a discard of a draft that is gone (404) leaves for the list with the error", async () => {
    serve();
    const router = renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("Lieferung vom 01.03.2026, 09:00");
    overrideDelete(() => Promise.resolve(new Response(null, { status: 404 })));

    await userEvent.click(screen.getByRole("button", { name: "Verwerfen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Lagerbewegung verwerfen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Verwerfen" }));

    await waitFor(() => expect(router.state.location.pathname).toBe("/start/lagerbewegungen"));
    expect(router.state.location.state).toEqual({
      statusMessage: { tone: "error", text: "Diese Lagerbewegung gibt es nicht mehr." },
    });
  });
});

/** Answers DELETE with `answer` and every other request as the fake server does. */
function overrideDelete(answer: () => Promise<Response>) {
  const base = fetchMock.getMockImplementation() as (
    url: string,
    init?: RequestInit,
  ) => Promise<Response>;
  fetchMock.mockImplementation((url: string, init?: RequestInit) =>
    init?.method === "DELETE" ? answer() : base(url, init),
  );
}
