// The sales page checks the register's card terminal in the background from the first article on (013 FR-011 / SC-006), so the
// payment step opens with a fresh status instead of the one from the page load.
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import { EAN_KERZE, REGISTER_1, REGISTER_ID, renderRoutes, setLayout } from "./posTestUtils";
import { serveCard, settle, terminal, terminalPolls, tick } from "./cardTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";
const routes = [
  {
    path: "/kassa/:id",
    element: (
      <main>
        <SalePage />
      </main>
    ),
  },
];

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

async function open(status: "online" | "offline") {
  setLayout(false);
  const served = serveCard({ registers: [{ ...REGISTER_1, cardTerminal: terminal(status) }] });
  renderRoutes(routes, `/kassa/${REGISTER_ID}`);
  const user = userEvent.setup({ delay: null, advanceTimers: vi.advanceTimersByTime });
  await screen.findByRole("textbox", { name: SCAN_LABEL });
  return { ...served, user };
}

describe("the card terminal on the sales page", () => {
  it("is not asked for while the basket is empty", async () => {
    const { fetchMock } = await open("online");
    await tick(30_000);
    expect(terminalPolls(fetchMock)).toBe(0);
  });

  it("is asked for at once with the first article, then every 10 s", async () => {
    const { fetchMock, user } = await open("online");
    await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
    await settle();
    expect(terminalPolls(fetchMock)).toBe(1);

    await tick(10_000);
    expect(terminalPolls(fetchMock)).toBe(2);
  });

  it("shows the fresh status in the payment step, not the one from the page load", async () => {
    const { server, user } = await open("offline");
    server.terminal = terminal("online");
    await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
    await settle();

    await user.click(screen.getByRole("button", { name: "Bezahlen" }));
    const card = (await screen.findByRole("radio", { name: "Karte" })) as HTMLButtonElement;
    expect(card.disabled).toBe(false);
    expect(document.body.textContent).not.toContain("Kartenterminal nicht erreichbar");
  });
});
