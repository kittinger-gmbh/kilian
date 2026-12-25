// Red until T076 (frontend/src/sections/pos/RegisterSelectionPage.tsx): the page is a stub that renders nothing.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Register selection", research R10 (remembered register).
// Tiles: buttons whose accessible name starts with the register name; `aria-pressed="true"` marks the preselected tile.
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { RegisterSelectionPage } from "../../../src/sections/pos/RegisterSelectionPage";
import { LAST_REGISTER_KEY } from "../../../src/sections/pos/lastRegister";
import type { Register } from "../../../src/sections/pos/types";
import {
  REGISTER_1,
  REGISTER_2,
  REGISTER_2_ID,
  REGISTER_3,
  REGISTER_3_ID,
  REGISTER_ID,
  cashier,
  eur,
  manager,
  renderRoutes,
  servePos,
  setLayout,
} from "./posTestUtils";

// The pages sit inside the shell's <main>, as in the app.
const selectionRoutes = [
  {
    path: "/kassa",
    element: (
      <main>
        <RegisterSelectionPage />
      </main>
    ),
  },
  { path: "/kassa/:id", element: <main>Verkauf</main> },
  { path: "/kassa/:id/tagesabschluss", element: <main>Tagesabschluss</main> },
  { path: "/admin/kassen", element: <main>Kassen</main> },
  { path: "/start", element: <main>Start</main> },
];

function open(registers: Register[], user = cashier) {
  setLayout(true);
  servePos({ registers });
  return renderRoutes(selectionRoutes, "/kassa", user);
}

const tile = (name: string) => screen.findByRole("button", { name: new RegExp(`^${name}`) });
const isPressed = (element: HTMLElement) => element.getAttribute("aria-pressed") === "true";

beforeEach(() => {
  window.localStorage.clear();
});

afterEach(() => {
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("register tiles", () => {
  it("shows name, location, cash state and the status text per day state", async () => {
    open([REGISTER_1, REGISTER_2]);

    const open1 = await tile("Kasse 1");
    expect(open1.textContent).toContain("Laden");
    expect(open1.textContent).toContain(`Kassastand ${eur(12.5)}`);
    expect(open1.textContent).toContain("Tag offen seit 09:15");

    const missing = await tile("Kasse 2");
    expect(missing.textContent).toContain("Tagesabschluss für 13.11.2026 fehlt");
  });

  it("shows Bereit for a register without a day and Tag abgeschlossen for a closed day", async () => {
    open([
      { ...REGISTER_1, dayStatus: "none", openDayDate: null, openedAt: null },
      { ...REGISTER_2, id: REGISTER_2_ID, name: "Kasse 2", dayStatus: "closed" },
    ]);
    expect((await tile("Kasse 1")).textContent).toContain("Bereit");
    expect((await tile("Kasse 2")).textContent).toContain("Tag abgeschlossen");
  });

  it("adds the card line with the terminal name and status only for a register with a terminal", async () => {
    open([
      { ...REGISTER_1, cardTerminal: { id: "t1", name: "Solo Theke", status: "offline" } },
      { ...REGISTER_2, id: REGISTER_2_ID, name: "Kasse 2", cardTerminal: null },
    ]);
    expect((await tile("Kasse 1")).textContent).toContain("Karte: Solo Theke – Nicht erreichbar");
    expect((await tile("Kasse 2")).textContent).not.toContain("Karte:");
  });
});

describe("preselection", () => {
  it("preselects the register remembered on this browser and focuses it", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_2_ID);
    setLayout(true);
    servePos({ registers: [REGISTER_1, REGISTER_2] });
    // Reached by "Kasse wechseln", so the remembered register is preselected instead of opened.
    const router = renderRoutes(selectionRoutes, "/start", cashier);
    await router.navigate("/kassa", { state: { chooseRegister: true } });

    const remembered = await tile("Kasse 2");
    expect(isPressed(remembered)).toBe(true);
    expect(isPressed(await tile("Kasse 1"))).toBe(false);
    await waitFor(() => expect(document.activeElement).toBe(remembered));
  });

  it("preselects the only active register", async () => {
    open([REGISTER_1]);
    expect(isPressed(await tile("Kasse 1"))).toBe(true);
  });

  it("does not preselect a remembered register that is deactivated", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_3_ID);
    open([REGISTER_1, REGISTER_2, REGISTER_3]);
    expect(isPressed(await tile("Kasse 1"))).toBe(false);
    expect(isPressed(await tile("Kasse 2"))).toBe(false);
  });

  it("works when the browser storage throws", async () => {
    const spy = vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new Error("blocked");
    });
    open([REGISTER_1, REGISTER_2]);
    expect(await tile("Kasse 1")).toBeTruthy();
    spy.mockRestore();
  });
});

describe("opening a register", () => {
  it("marks Kassa öffnen as a primary touch target (56 px, FR-045)", async () => {
    open([REGISTER_1, REGISTER_2]);
    expect(
      (await screen.findByRole("button", { name: "Kassa öffnen" })).getAttribute("data-touch"),
    ).toBe("primary");
  });

  it("Kassa öffnen opens the selected register", async () => {
    const user = userEvent.setup();
    const router = open([REGISTER_1, REGISTER_2]);
    await user.click(await tile("Kasse 1"));
    await user.click(screen.getByRole("button", { name: "Kassa öffnen" }));
    expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_ID}`);
  });

  it("opens the closing screen of a register whose earlier day is still open", async () => {
    const user = userEvent.setup();
    const router = open([REGISTER_1, REGISTER_2]);
    await user.click(await tile("Kasse 2"));
    await user.click(screen.getByRole("button", { name: "Kassa öffnen" }));
    expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_2_ID}/tagesabschluss`);
  });
});

describe("no active register", () => {
  it("says so and offers no link for a User", async () => {
    open([REGISTER_3]);
    expect(await screen.findByText("Es gibt noch keine aktive Kassa.")).toBeTruthy();
    expect(screen.queryByRole("link", { name: "Kassen verwalten" })).toBeNull();
  });

  it("links an Admin to Kassen verwalten", async () => {
    open([REGISTER_3], manager);
    const link = await screen.findByRole("link", { name: "Kassen verwalten" });
    expect(link.getAttribute("href")).toBe("/admin/kassen");
  });
});

describe("accessibility", () => {
  it("has no axe violations", async () => {
    open([REGISTER_1, REGISTER_2]);
    await tile("Kasse 1");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("fiscal status lines and unprinted receipts (feature 012)", () => {
  const fiscal = (over: Partial<Register["fiscal"]>): Register => ({
    ...REGISTER_1,
    fiscal: { ...REGISTER_1.fiscal, ...over },
  });

  it("shows 'Nicht fiskalisiert' as a warning line with an icon", async () => {
    open([fiscal({ status: "notFiscalized", printerReady: false })]);
    const kasse = await tile("Kasse 1");
    expect(kasse.textContent).toContain("Nicht fiskalisiert");
    expect(kasse.textContent).not.toContain("Bondrucker nicht bereit");
    const line = Array.from(kasse.querySelectorAll("span")).find((span) =>
      span.textContent?.includes("Nicht fiskalisiert"),
    );
    expect(line?.querySelector("svg")).not.toBeNull();
  });

  it("shows the outage with its time", async () => {
    open([
      fiscal({
        outageSince: new Date(2026, 10, 14, 10, 5).toISOString(),
        outageKind: "deviceFailed",
      }),
    ]);
    expect((await tile("Kasse 1")).textContent).toContain(
      "Sicherheitseinrichtung ausgefallen seit 10:05",
    );
  });

  it("shows 'Bondrucker nicht bereit' only for a register in operation", async () => {
    open([fiscal({ printerReady: false }), { ...REGISTER_2, dayStatus: "open" }]);
    expect((await tile("Kasse 1")).textContent).toContain("Bondrucker nicht bereit");
    expect((await tile("Kasse 2")).textContent).not.toContain("Bondrucker nicht bereit");
  });

  it("shows no fiscal line for a healthy register", async () => {
    open([REGISTER_1]);
    const text = (await tile("Kasse 1")).textContent ?? "";
    for (const unwanted of ["Nicht fiskalisiert", "Sicherheitseinrichtung", "Bondrucker"]) {
      expect(text).not.toContain(unwanted);
    }
    expect(document.body.textContent).not.toContain("Belege nicht gedruckt");
  });

  it("links 'Belege nicht gedruckt: {n}' to the review's Belege, outside the tile button", async () => {
    open([fiscal({ receiptsNotPrinted: 3 })]);
    await tile("Kasse 1");
    const link = await screen.findByRole("link", { name: "Belege nicht gedruckt: 3" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER_ID}/tagesabschluss#belege`);
    expect(link.closest("button")).toBeNull();
    expect(link.closest("p")?.querySelector("svg")).not.toBeNull();
  });

  it("has no axe violations with all lines", async () => {
    open([
      fiscal({
        printerReady: false,
        receiptsNotPrinted: 2,
        outageSince: new Date(2026, 10, 14, 10, 5).toISOString(),
        outageKind: "middlewareUnreachable",
      }),
    ]);
    await tile("Kasse 1");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("message handed over from the closing screen", () => {
  it("shows the success message of the router state once", async () => {
    setLayout(true);
    servePos({ registers: [REGISTER_1] });
    const router = renderRoutes(selectionRoutes, `/kassa/${REGISTER_2_ID}/tagesabschluss`, cashier);
    await router.navigate("/kassa", {
      state: { statusMessage: { tone: "success", text: "Tag 13.11.2026 abgeschlossen." } },
    });
    expect(await screen.findByText("Tag 13.11.2026 abgeschlossen.")).toBeTruthy();
    await waitFor(() => expect(router.state.location.state).toBeNull());
  });
});

describe("opening the last register automatically", () => {
  it("opens the sale screen of the remembered register and replaces the history entry", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_ID);
    setLayout(true);
    servePos({ registers: [REGISTER_1, REGISTER_2] });
    const router = renderRoutes(selectionRoutes, "/start", cashier);
    await router.navigate("/kassa");
    await waitFor(() => expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_ID}`));
    await router.navigate(-1);
    expect(router.state.location.pathname).toBe("/start");
  });

  it("opens the closing screen when the remembered register misses a closing", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_2_ID);
    const router = open([REGISTER_1, REGISTER_2]);
    await waitFor(() =>
      expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_2_ID}/tagesabschluss`),
    );
  });

  it("shows the loading state, not the selection, while it decides", () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_ID);
    open([REGISTER_1, REGISTER_2]);
    expect(screen.queryByRole("button", { name: "Kassa öffnen" })).toBeNull();
  });

  it("shows the selection when the remembered register is deactivated", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_3_ID);
    const router = open([REGISTER_1, REGISTER_2, REGISTER_3]);
    await tile("Kasse 1");
    expect(router.state.location.pathname).toBe("/kassa");
  });

  it("shows the selection when the remembered register no longer exists", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, "gone");
    const router = open([REGISTER_1, REGISTER_2]);
    await tile("Kasse 1");
    expect(router.state.location.pathname).toBe("/kassa");
  });

  it("shows the selection when nothing is remembered, even with one register", async () => {
    const router = open([REGISTER_1]);
    await tile("Kasse 1");
    expect(router.state.location.pathname).toBe("/kassa");
  });

  it("shows the selection after Kasse wechseln (router state chooseRegister)", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_ID);
    setLayout(true);
    servePos({ registers: [REGISTER_1, REGISTER_2] });
    const router = renderRoutes(selectionRoutes, `/kassa/${REGISTER_ID}`, cashier);
    await router.navigate("/kassa", { state: { chooseRegister: true } });
    await tile("Kasse 1");
    expect(router.state.location.pathname).toBe("/kassa");
  });

  it("does not open a register when a message is handed over", async () => {
    window.localStorage.setItem(LAST_REGISTER_KEY, REGISTER_ID);
    setLayout(true);
    servePos({ registers: [REGISTER_1, REGISTER_2] });
    const router = renderRoutes(selectionRoutes, `/kassa/${REGISTER_2_ID}/tagesabschluss`, cashier);
    await router.navigate("/kassa", {
      state: { statusMessage: { tone: "success", text: "Tag 13.11.2026 abgeschlossen." } },
    });
    expect(await screen.findByText("Tag 13.11.2026 abgeschlossen.")).toBeTruthy();
    await tile("Kasse 1");
    await waitFor(() => expect(router.state.location.state).toBeNull());
    expect(router.state.location.pathname).toBe("/kassa");
  });
});
