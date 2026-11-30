// Red until T102 (SalePage.tsx: the banner of a closed day has no "Tag wieder öffnen" action yet and a closed register
// shows no reopen confirmation). Contract: ui-routes.md "Sales screen" (Closed / blocked) and "Day closing" / reopen.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import { t } from "../../../src/i18n/de";
import {
  REGISTER_1,
  REGISTER_2,
  REGISTER_ID,
  REGISTER_2_ID,
  cashier,
  renderRoutes,
  setLayout,
} from "./posTestUtils";
import { CLOSING_ID, overviewOf, reopenRequests, serveClosing } from "./closingTestUtils";
import type { Register } from "../../../src/sections/pos/types";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";

const saleRoutes = [
  {
    path: "/kassa/:id",
    element: (
      <main>
        <SalePage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
  { path: "/kassa/:id/tagesabschluss", element: <main>Tagesabschluss</main> },
];

const closedRegister: Register = {
  ...REGISTER_1,
  dayStatus: "closed",
  openDayDate: null,
  openedAt: null,
};
const missingRegister: Register = REGISTER_2;

beforeEach(() => {
  setLayout(false);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("SalePage banner of a closed day", () => {
  it("says the day is closed and offers Tag wieder öffnen when the server allows it", async () => {
    serveClosing({
      registers: [closedRegister],
      overviews: [
        overviewOf({
          dayStatus: "closed",
          dayState: "closed",
          canReopen: true,
          closingId: CLOSING_ID,
        }),
      ],
    });
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`, cashier);

    expect(await screen.findByText(t("pos.banner.closed"))).toBeTruthy();
    expect(screen.getByRole("button", { name: t("pos.banner.reopen") })).toBeTruthy();
    expect(screen.queryByRole("textbox", { name: SCAN_LABEL })).toBeNull();
  });

  it("says the day is closed without the reopen action when the server does not allow it", async () => {
    serveClosing({
      registers: [closedRegister],
      overviews: [
        overviewOf({
          dayStatus: "closed",
          dayState: "closed",
          canReopen: false,
          closingId: CLOSING_ID,
        }),
      ],
    });
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`, cashier);

    expect(await screen.findByText(t("pos.banner.closed"))).toBeTruthy();
    expect(screen.queryByRole("button", { name: t("pos.banner.reopen") })).toBeNull();
  });

  it("reopens after the confirmation, and the scan field comes back", async () => {
    const user = userEvent.setup();
    const register = { ...closedRegister };
    const fetchMock = serveClosing({
      registers: [register],
      overviews: [
        overviewOf({
          dayStatus: "closed",
          dayState: "closed",
          canReopen: true,
          closingId: CLOSING_ID,
        }),
      ],
    });
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`, cashier);

    await user.click(await screen.findByRole("button", { name: t("pos.banner.reopen") }));
    const dialog = await screen.findByRole("alertdialog", { name: "Kassentag wieder öffnen?" });
    expect(reopenRequests(fetchMock)).toEqual([]);
    await user.click(within(dialog).getByRole("button", { name: "Wieder öffnen" }));

    await waitFor(() => expect(reopenRequests(fetchMock)).toEqual([CLOSING_ID]));
    expect(await screen.findByRole("textbox", { name: SCAN_LABEL })).toBeTruthy();
  });

  it("is accessible", async () => {
    serveClosing({
      registers: [closedRegister],
      overviews: [
        overviewOf({
          dayStatus: "closed",
          dayState: "closed",
          canReopen: true,
          closingId: CLOSING_ID,
        }),
      ],
    });
    renderRoutes(saleRoutes, `/kassa/${REGISTER_ID}`, cashier);
    await screen.findByText(t("pos.banner.closed"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("SalePage banner of a missing closing", () => {
  it("names the earlier day and offers the closing screen instead of the scan field", async () => {
    const user = userEvent.setup();
    serveClosing({ registers: [missingRegister] });
    const router = renderRoutes(saleRoutes, `/kassa/${REGISTER_2_ID}`, cashier);

    expect(
      await screen.findByText(t("pos.banner.closingMissing", { date: "13.11.2026" })),
    ).toBeTruthy();
    expect(screen.queryByRole("textbox", { name: SCAN_LABEL })).toBeNull();

    await user.click(screen.getByRole("link", { name: t("pos.banner.toClosing") }));
    expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_2_ID}/tagesabschluss`);
  });
});
