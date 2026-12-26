// Red until T101 (frontend/src/sections/pos/DayClosingsPage.tsx) exists: the page is a stub that renders nothing.
// Contract: ui-routes.md "Closings list" (columns, "Wieder geöffnet", row → overview of that day, "Tag wieder öffnen" with
// its confirmation only for today's latest closing), openapi `listDayClosings` and `reopenDay`. Whether "Tag wieder
// öffnen" is offered is the server's decision (`DayClosing.canReopen`), never the browser clock.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DayClosingsPage } from "../../../src/sections/pos/DayClosingsPage";
import { t } from "../../../src/i18n/de";
import { REGISTER_ID, cashier, eur, renderRoutes, setLayout } from "./posTestUtils";
import {
  CLOSING_ID,
  OLDER_CLOSING_ID,
  TODAY,
  YESTERDAY,
  closingOf,
  overviewOf,
  reopenRequests,
  serveClosing,
} from "./closingTestUtils";

const routes = [
  {
    path: "/kassa/:id/tagesabschluesse",
    element: (
      <main>
        <DayClosingsPage />
      </main>
    ),
  },
  { path: "/kassa/:id/tagesabschluss", element: <main>Tagesabschluss</main> },
  { path: "/kassa", element: <main>Auswahl</main> },
];

beforeEach(() => {
  setLayout(false);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

function openList(closings: ReturnType<typeof closingOf>[]) {
  const fetchMock = serveClosing({ overviews: [overviewOf()], closings });
  const router = renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluesse`, cashier);
  return { fetchMock, router };
}

/** The latest closing of today, not reopened: the server allows Tag wieder öffnen. */
const todayClosing = closingOf({
  id: CLOSING_ID,
  date: TODAY,
  counted: 165.6,
  expected: 165.6,
  figures: { ...overviewOf().day!.figures, grossTurnover: 65.6 },
  closedAt: new Date(2026, 10, 14, 17, 45).toISOString(),
  canReopen: true,
});

const yesterdayClosing = closingOf({
  id: OLDER_CLOSING_ID,
  date: YESTERDAY,
  counted: 120,
  expected: 120,
  lastNumber: 9,
  closedAt: new Date(2026, 10, 13, 18, 5).toISOString(),
});

describe("DayClosingsPage", () => {
  it("shows the register name and a Kasse wechseln link that asks for the selection", async () => {
    const { router } = openList([todayClosing]);
    expect((await screen.findByTestId("register-name")).textContent).toContain("Kasse 1");
    await userEvent.click(screen.getByRole("link", { name: "Kasse wechseln" }));
    expect(router.state.location.pathname).toBe("/kassa");
    expect(router.state.location.state).toEqual({ chooseRegister: true });
  });

  it("sets the document title to Tagesabschlüsse with the register name", async () => {
    openList([todayClosing]);
    await screen.findByRole("columnheader", { name: "Datum" });
    await waitFor(() => expect(document.title).toBe("Tagesabschlüsse Kasse 1 – KILIAN"));
  });

  it("lists the closings with the columns of the contract, newest first", async () => {
    openList([todayClosing, yesterdayClosing]);
    for (const column of ["Datum", "Soll", "Gezählt", "Umsatz", "Abgeschlossen von / um"]) {
      expect(await screen.findByRole("columnheader", { name: column })).toBeTruthy();
    }
    const rows = await screen.findAllByRole("row");
    const today = rows.findIndex((row) => row.textContent?.includes("14.11.2026"));
    const yesterday = rows.findIndex((row) => row.textContent?.includes("13.11.2026"));
    expect(today).toBeGreaterThan(0);
    expect(yesterday).toBeGreaterThan(today);
  });

  it("shows target, counted amount, turnover and who closed when", async () => {
    openList([todayClosing]);
    const row = (await screen.findByRole("link", { name: "14.11.2026" })).closest(
      "tr",
    ) as HTMLElement;
    expect(row.textContent).toContain(eur(165.6));
    expect(row.textContent).toContain(eur(65.6));
    expect(row.textContent).toContain("Erika Muster");
    expect(row.textContent).toContain("17:45");
  });

  it("shows Verrechnung as its own figure next to the turnover, only when the day has such amounts", async () => {
    openList([
      closingOf({
        ...todayClosing,
        figures: { ...todayClosing.figures, grossTurnover: 12, clearingTotal: 5 },
      }),
      yesterdayClosing,
    ]);
    const rows = (await screen.findAllByRole("row")).slice(1);
    expect(rows[0]!.textContent).toContain(`Verrechnung (ohne USt): ${eur(5)}`);
    expect(rows[1]!.textContent).not.toContain("Verrechnung");
  });

  it("marks a reopened closing with the tag Wieder geöffnet", async () => {
    openList([
      closingOf({
        id: OLDER_CLOSING_ID,
        date: YESTERDAY,
        reopenedAt: new Date(2026, 10, 14, 9, 0).toISOString(),
        reopenedBy: "Erika Muster",
      }),
    ]);
    const row = (await screen.findByRole("link", { name: "13.11.2026" })).closest(
      "tr",
    ) as HTMLElement;
    expect(row.textContent).toContain(t("pos.closings.reopened"));
  });

  it("a row opens the overview of that day", async () => {
    const user = userEvent.setup();
    const { router } = openList([yesterdayClosing]);
    await user.click(await screen.findByRole("link", { name: "13.11.2026" }));
    expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_ID}/tagesabschluss`);
    expect(router.state.location.search).toBe("?datum=2026-11-13");
  });

  it("offers Tag wieder öffnen only where the server allows it (canReopen)", async () => {
    openList([todayClosing, yesterdayClosing]);
    await screen.findByRole("link", { name: "14.11.2026" });
    expect(screen.getAllByRole("button", { name: t("pos.banner.reopen") })).toHaveLength(1);
    const yesterdayRow = (await screen.findByRole("link", { name: "13.11.2026" })).closest(
      "tr",
    ) as HTMLElement;
    expect(within(yesterdayRow).queryByRole("button", { name: t("pos.banner.reopen") })).toBeNull();
  });

  it("offers no reopen for an older latest closing the server does not allow", async () => {
    openList([yesterdayClosing]);
    await screen.findByRole("link", { name: "13.11.2026" });
    expect(screen.queryByRole("button", { name: t("pos.banner.reopen") })).toBeNull();
  });

  it("offers no reopen for a closing that was reopened already", async () => {
    openList([
      closingOf({
        id: CLOSING_ID,
        date: TODAY,
        reopenedAt: new Date(2026, 10, 14, 9, 0).toISOString(),
        reopenedBy: "Erika Muster",
        canReopen: false,
      }),
    ]);
    await screen.findByRole("link", { name: "14.11.2026" });
    expect(screen.queryByRole("button", { name: t("pos.banner.reopen") })).toBeNull();
  });

  it("reopens after the confirmation only", async () => {
    const user = userEvent.setup();
    const { fetchMock } = openList([todayClosing]);
    await user.click(await screen.findByRole("button", { name: t("pos.banner.reopen") }));

    const dialog = await screen.findByRole("alertdialog", { name: "Kassentag wieder öffnen?" });
    expect(dialog.textContent).toContain(
      "Danach muss der Tag erneut gezählt und abgeschlossen werden.",
    );
    expect(reopenRequests(fetchMock)).toEqual([]);

    await user.click(within(dialog).getByRole("button", { name: "Wieder öffnen" }));
    await waitFor(() => expect(reopenRequests(fetchMock)).toEqual([CLOSING_ID]));
  });

  it("is accessible", async () => {
    openList([todayClosing, yesterdayClosing]);
    await screen.findByRole("link", { name: "14.11.2026" });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
