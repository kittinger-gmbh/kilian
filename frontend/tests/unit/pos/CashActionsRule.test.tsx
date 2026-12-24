// Feature 012 (T085, T087, T094): the cash actions of the sales screen. "Einlage", "Entnahme" and "Nullbeleg" are
// disabled while the basket has lines or a card payment runs, with the hint linked by `aria-describedby`; scans add
// nothing while a cash or null dialog is open; the outage banner and the block of a register that is not fiscalized.
// Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Kassa: sales screen (changed)" and "Kassa:
// selection page (changed)". Card payments in the guard are covered by the card tests (013).
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import type { Register } from "../../../src/sections/pos/types";
import {
  EAN_KERZE,
  REGISTER_1,
  REGISTER_ID,
  json,
  renderRoutes,
  saleAnswer,
  setLayout,
} from "./posTestUtils";
import { serveCard, settle, tick } from "./cardTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";
const HINT = "Zuerst den Verkauf abschließen oder verwerfen.";
const PRINT_ID = "0195f6a0-0000-7000-8000-0000000000bb";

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

const withFiscal = (fiscal: Partial<Register["fiscal"]>): Register => ({
  ...REGISTER_1,
  fiscal: { ...REGISTER_1.fiscal, ...fiscal },
});

const nullAnswer = {
  transactionId: "0195f6a0-0000-7000-8000-0000000000ee",
  number: 8,
  kind: "null",
  fiscal: { status: "signed", receiptNumber: "KASSE1-8", cashBoxIdentification: "KASSE1" },
  receiptPrint: { id: PRINT_ID, outcome: "queued" },
  endedOutage: false,
};

/** The sales screen with the card server of 013 underneath; `POST …/special-receipts` answers the null receipt. */
function open(registers: Register[] = [REGISTER_1]) {
  setLayout(false);
  const served = serveCard({
    registers,
    sale: (body) =>
      json(201, { ...saleAnswer(body), receiptPrint: { id: PRINT_ID, outcome: "queued" } }),
  });
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    if (init?.method === "POST" && url.endsWith(`/api/registers/${REGISTER_ID}/special-receipts`)) {
      return Promise.resolve(json(201, nullAnswer));
    }
    return served.fetchMock(url, init);
  });
  vi.stubGlobal("fetch", fetchMock);
  renderRoutes(routes, `/kassa/${REGISTER_ID}`);
  const user = userEvent.setup({ delay: null, advanceTimers: vi.advanceTimersByTime });
  return { fetchMock, user };
}

/** The text of the element `aria-describedby` points to. */
const describedText = (el: HTMLElement) =>
  document.getElementById(el.getAttribute("aria-describedby") ?? "")?.textContent ?? null;

const scanField = () => screen.findByRole("textbox", { name: SCAN_LABEL });
const lookups = (fetchMock: ReturnType<typeof open>["fetchMock"]) =>
  fetchMock.mock.calls.filter(([url]) => String(url).includes("/lookup")).length;

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("cash actions while a sale is open", () => {
  it("disables Einlage, Entnahme and Nullbeleg with the hint linked to them once the basket has lines", async () => {
    const { user } = open();
    await user.type(await scanField(), `${EAN_KERZE}{Enter}`);
    await settle();

    for (const name of ["Einlage", "Entnahme", "Nullbeleg"]) {
      const button = screen.getByRole("button", { name });
      expect((button as HTMLButtonElement).disabled).toBe(true);
      expect(describedText(button)).toBe(HINT);
    }
  });

  it("enables Nullbeleg on an empty basket and opens its dialog", async () => {
    const { user } = open();
    await scanField();

    const button = screen.getByRole("button", { name: "Nullbeleg" });
    expect((button as HTMLButtonElement).disabled).toBe(false);
    expect(button.getAttribute("aria-describedby")).toBeNull();
    await user.click(button);
    expect(await screen.findByRole("heading", { name: "Nullbeleg erstellen?" })).toBeTruthy();
  });

  it("ignores a scan while the null receipt dialog is open", async () => {
    const { fetchMock, user } = open();
    await scanField();
    await user.click(screen.getByRole("button", { name: "Nullbeleg" }));
    await screen.findByRole("heading", { name: "Nullbeleg erstellen?" });
    const before = lookups(fetchMock);

    await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
    await tick(500);

    expect(lookups(fetchMock)).toBe(before);
  });
});

describe("the outage banner and a register that is not fiscalized", () => {
  it("shows the device failure banner above the basket and ends the outage through the null receipt", async () => {
    const since = new Date(2026, 11, 3, 9, 5).toISOString();
    const { user } = open([withFiscal({ outageKind: "deviceFailed", outageSince: since })]);
    await scanField();

    expect(
      screen.getByText(
        "Sicherheitseinrichtung ausgefallen seit 09:05. Belege werden als Ausfallbelege gedruckt.",
      ),
    ).toBeTruthy();
    await user.click(screen.getByRole("button", { name: "Nullbeleg erstellen (Ausfall beenden)" }));
    expect(await screen.findByRole("heading", { name: "Nullbeleg erstellen?" })).toBeTruthy();
  });

  it("blocks the sale of a register that is not fiscalized", async () => {
    open([withFiscal({ status: "notFiscalized" })]);

    expect(
      await screen.findByText(
        "Diese Kassa ist noch nicht fiskalisiert. Eine Administratorin oder ein Administrator muss sie zuerst einrichten.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("textbox", { name: SCAN_LABEL })).toBeNull();
    await waitFor(() => expect(screen.getByRole("heading", { level: 1 })).toBeTruthy());
  });
});
