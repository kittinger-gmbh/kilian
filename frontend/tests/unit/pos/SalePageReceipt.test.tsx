// Feature 012 (T073): the receipt on the sales screen. The server prints automatically; the screen only follows the outcome
// in the status bar, offers "Beleg drucken", shows "Belege nicht gedruckt: {n}" and the FR-022a warning.
// Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Kassa: sales screen (changed)".
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import type { Register } from "../../../src/sections/pos/types";
import {
  EAN_KERZE,
  REGISTER_1,
  REGISTER_ID,
  eur,
  json,
  printResult,
  renderRoutes,
  saleAnswer,
  setLayout,
} from "./posTestUtils";
import {
  CARD_SALE_ID,
  cardPayment,
  serveCard,
  settle,
  settledSale,
  terminal,
  tick,
} from "./cardTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";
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
  { path: "/kassa/:id/tagesabschluss", element: <main>Tagesabschluss</main> },
];

const withFiscal = (
  fiscal: Partial<Register["fiscal"]>,
  extra: Partial<Register> = {},
): Register => ({
  ...REGISTER_1,
  ...extra,
  fiscal: { ...REGISTER_1.fiscal, ...fiscal },
});

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

type Options = Parameters<typeof serveCard>[0];

async function open(options: Options = {}) {
  setLayout(false);
  const served = serveCard({
    registers: [REGISTER_1],
    sale: (body) =>
      json(201, { ...saleAnswer(body), receiptPrint: { id: PRINT_ID, outcome: "queued" } }),
    ...options,
  });
  renderRoutes(routes, `/kassa/${REGISTER_ID}`);
  const user = userEvent.setup({ delay: null, advanceTimers: vi.advanceTimersByTime });
  await screen.findByRole("textbox", { name: SCAN_LABEL });
  return { ...served, user };
}

async function sellInCash(user: ReturnType<typeof userEvent.setup>) {
  await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
  await settle();
  await user.click(screen.getByRole("button", { name: "Bezahlen" }));
  await user.click(await screen.findByRole("button", { name: "Verkauf abschließen" }));
  await settle();
}

const text = () => document.body.textContent ?? "";
const printPosts = (fetchMock: ReturnType<typeof serveCard>["fetchMock"]) =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url).endsWith("/receipt-prints") && init?.method === "POST",
  );

describe("the receipt after 'Verkauf abschließen'", () => {
  it("shows 'Beleg wird gedruckt …', then 'Beleg {Nr} gedruckt.', and starts no print itself", async () => {
    let polls = 0;
    const { fetchMock, user } = await open({
      receiptPrint: () =>
        json(200, polls++ < 2 ? printResult({ outcome: "pending" }) : printResult()),
    });
    await sellInCash(user);

    expect(text()).toContain(`Verkauf 2 über ${eur(9.9)} abgeschlossen. Beleg wird gedruckt …`);
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(0);
    await tick(1_500);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
    expect(printPosts(fetchMock)).toHaveLength(0);
  });

  it("a failed print is an error with 'Beleg drucken', the basket stays empty and 'Beleg drucken' prints", async () => {
    const printed: string[] = [];
    const { fetchMock, user } = await open({
      registers: [
        withFiscal({}, { receiptPrinter: { id: "p1", name: "Bon Laden", status: "ready" } }),
      ],
      receiptPrint: (printId) =>
        printId === PRINT_ID
          ? json(
              200,
              printResult({
                outcome: "failed",
                reason: "printerUnavailable",
                printerStatus: "notConnected",
              }),
            )
          : json(200, printResult()),
      printReceipt: (_transactionId, printId) => {
        printed.push(printId);
        return json(200, printResult({ outcome: "queued" }));
      },
    });
    await sellInCash(user);
    await tick(1_000);

    expect(screen.getByRole("alert").textContent).toContain(
      "Der Beleg wurde nicht gedruckt: Bondrucker „Bon Laden“ ist nicht verbunden.",
    );
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(0);

    await user.click(screen.getByRole("button", { name: "Beleg drucken" }));
    await settle();
    expect(printed).toHaveLength(1);
    expect(printed[0]).not.toBe(PRINT_ID);
    expect(printPosts(fetchMock)).toHaveLength(1);
    await tick(1_000);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
  });

  it("the next sale is not blocked by a receipt that is still printing", async () => {
    const { user } = await open({
      receiptPrint: () => json(200, printResult({ outcome: "queued" })),
    });
    await sellInCash(user);

    const scan = screen.getByRole("textbox", { name: SCAN_LABEL });
    await user.type(scan, `${EAN_KERZE}{Enter}`);
    await settle();
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(1);
  });
});

describe("'Belege nicht gedruckt: {n}'", () => {
  it("is a warning line under the register name linking to the review's Belege", async () => {
    await open({ registers: [withFiscal({ receiptsNotPrinted: 2 })] });

    const link = screen.getByRole("link", { name: "Belege nicht gedruckt: 2" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER_ID}/tagesabschluss#belege`);
    expect(link.closest("p")?.querySelector("svg")).not.toBeNull();
  });

  it("is absent without unprinted receipts", async () => {
    await open();
    expect(text()).not.toContain("Belege nicht gedruckt");
  });

  it("follows the register after a print ended: the count is read again", async () => {
    const registers = [withFiscal({ receiptsNotPrinted: 1 })];
    const { user } = await open({
      registers,
      receiptPrint: () => json(200, printResult()),
    });
    expect(screen.getByRole("link", { name: "Belege nicht gedruckt: 1" })).toBeTruthy();
    registers[0] = withFiscal({ receiptsNotPrinted: 0 });
    await sellInCash(user);
    await tick(1_000);
    expect(text()).not.toContain("Belege nicht gedruckt");
  });
});

describe("the Bondrucker is not ready (FR-022a)", () => {
  it("warns on the payment step, 'Verkauf abschließen' stays enabled", async () => {
    const { user } = await open({ registers: [withFiscal({ printerReady: false })] });
    await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
    await settle();
    await user.click(screen.getByRole("button", { name: "Bezahlen" }));

    expect(
      await screen.findByText("Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden."),
    ).toBeTruthy();
    expect(
      (screen.getByRole("button", { name: "Verkauf abschließen" }) as HTMLButtonElement).disabled,
    ).toBe(false);
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("card sales", () => {
  it("follows the receipt after the card success in the tab that followed the payment", async () => {
    const { server, user } = await open({
      registers: [{ ...REGISTER_1, cardTerminal: terminal() }],
      receiptPrint: () => json(200, printResult({ outcome: "pending" })),
    });
    await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
    await settle();
    await user.click(screen.getByRole("button", { name: "Bezahlen" }));
    await user.click(await screen.findByRole("radio", { name: "Karte" }));
    await user.click(screen.getByRole("button", { name: "Kartenzahlung starten" }));
    await settle();

    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
      transactionId: CARD_SALE_ID,
      receiptPrint: { id: PRINT_ID, outcome: "queued" },
    });
    await tick(1_000);

    expect(text()).toContain(
      `Verkauf 7 über ${eur(9.9)} abgeschlossen (Karte). Beleg wird gedruckt …`,
    );
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(0);
  });

  it("a payment confirmed late is not printed: warning text with 'Beleg drucken'", async () => {
    const printed: string[] = [];
    const { server, user } = await open({
      registers: [{ ...REGISTER_1, cardTerminal: terminal() }],
      printReceipt: (transactionId, printId) => {
        printed.push(`${transactionId}:${printId}`);
        return json(200, printResult({ outcome: "queued" }));
      },
      receiptPrint: () => json(200, printResult()),
    });
    await user.type(screen.getByRole("textbox", { name: SCAN_LABEL }), `${EAN_KERZE}{Enter}`);
    await settle();
    await user.click(screen.getByRole("button", { name: "Bezahlen" }));
    await user.click(await screen.findByRole("radio", { name: "Karte" }));
    await user.click(screen.getByRole("button", { name: "Kartenzahlung starten" }));
    await settle();
    server.current = cardPayment({ status: "unclear", progress: null });
    await tick(1_000);
    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
      transactionId: CARD_SALE_ID,
      receiptPrint: null,
    });
    await tick(1_000);

    expect(text()).toContain(
      `Kartenzahlung nachträglich bestätigt. Verkauf 7 über ${eur(9.9)} abgeschlossen. Beleg nicht gedruckt.`,
    );
    await user.click(screen.getByRole("button", { name: "Beleg drucken" }));
    await settle();
    expect(printed).toHaveLength(1);
    expect(printed[0]!.startsWith(`${CARD_SALE_ID}:`)).toBe(true);
  });
});

describe("deposit and withdrawal", () => {
  it("print nothing by themselves: the success message offers 'Beleg drucken'", async () => {
    const printed: string[] = [];
    const { fetchMock, user } = await open({
      printReceipt: (transactionId, printId) => {
        printed.push(`${transactionId}:${printId}`);
        return json(200, printResult({ outcome: "queued" }));
      },
      receiptPrint: () => json(200, printResult()),
    });
    const base = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "POST" && url.endsWith("/cash-movements")) {
        const body = JSON.parse(String(init.body)) as { id: string };
        return Promise.resolve(
          json(201, {
            id: body.id,
            number: 1,
            kind: "deposit",
            amount: 100,
            balanceAfter: 112.5,
            reason: "Wechselgeld",
            register: { id: REGISTER_ID, name: "Kasse 1" },
            businessDay: "2026-11-14",
            fiscal: { status: "signed", receiptNumber: "KASSE1-3" },
          }),
        );
      }
      return base(url, init);
    });

    await user.click(screen.getByRole("button", { name: "Einlage" }));
    await user.click(screen.getByRole("button", { name: /^Betrag/ }));
    for (const key of ["1", "0", "0"]) await user.click(screen.getByRole("button", { name: key }));
    await user.click(screen.getByRole("button", { name: "OK" }));
    await user.click(screen.getByRole("button", { name: "Wechselgeld" }));
    await user.click(screen.getByRole("button", { name: "Speichern" }));
    await settle();

    expect(text()).toContain(`Einlage 1 über ${eur(100)} gespeichert.`);
    expect(printPosts(fetchMock)).toHaveLength(0);
    await user.click(screen.getByRole("button", { name: "Beleg drucken" }));
    await settle();
    expect(printed).toHaveLength(1);
    await tick(1_000);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
  });
});
