// Feature 012 (T109): printing from the day screen. The rows of "Belege", "Einlagen" and "Entnahmen" carry a quiet icon button
// "Beleg {Nr} drucken" / "Belegkopie {Nr} drucken"; the count step has the checkbox "Tagesbericht drucken" (off on every
// visit, disabled without a Bondrucker) and sends the denominations; the day report outcome and "Tagesbericht drucken" on a
// closed day. Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Kassa: day closing review and count" and
// openapi `printReceipt`, `closeDay`, `printDayReport`.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DayClosingPage } from "../../../src/sections/pos/DayClosingPage";
import type { RegisterTransaction } from "../../../src/sections/pos/types";
import { t } from "../../../src/i18n/de";
import {
  REGISTER_1,
  REGISTER_ID,
  cashier,
  json,
  printResult,
  renderRoutes,
  setLayout,
} from "./posTestUtils";
import {
  CLOSING_ID,
  closeRequests,
  closingOf,
  goToCount,
  overviewOf,
  serveClosing,
} from "./closingTestUtils";

const routes = [
  {
    path: "/kassa/:id/tagesabschluss",
    element: (
      <main>
        <DayClosingPage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
];

const PRINTER = { id: "0195f6a0-0000-7000-8000-0000000000a1", name: "Bon 1", status: "ready" };
const WITH_PRINTER = { ...REGISTER_1, receiptPrinter: PRINTER } as typeof REGISTER_1;
const printed = { status: "printed", copies: 1 } as const;
const notPrinted = { status: "notPrinted", copies: 0 } as const;

function tx(
  patch: Partial<RegisterTransaction> & Pick<RegisterTransaction, "number" | "kind">,
): RegisterTransaction {
  return {
    id: `0195f6a0-0000-7000-8000-00000000b${String(Number(patch.number)).padStart(3, "0")}`,
    recordedAt: new Date(2026, 10, 14, 9, Number(patch.number)).toISOString(),
    recordedBy: "Erika Muster",
    amount: 10,
    balanceAfter: 110,
    reason: null,
    lineCount: null,
    cancelledBy: null,
    cancels: null,
    paymentMethod: null,
    print: notPrinted,
    ...patch,
  } as RegisterTransaction;
}

function dayWithEntries(register = WITH_PRINTER) {
  const overview = overviewOf();
  overview.register = { ...register, balance: 165.6, dayStatus: "open" };
  overview.transactions = [
    tx({ number: 4, kind: "sale", amount: 40, paymentMethod: "cash", print: printed }),
    tx({ number: 3, kind: "withdrawal", amount: -5, reason: "Bank" }),
    tx({ number: 2, kind: "deposit", amount: 20, reason: "Wechselgeld", print: printed }),
    tx({ number: 1, kind: "sale", amount: 10, paymentMethod: "cash" }),
  ];
  return overview;
}

interface Served {
  printReceipt?: (transactionId: string, printId: string) => Response;
  closing?: (body: unknown) => Response;
  dayReportPrint?: (date: string) => Response;
}

/** The closing server plus the receipt print endpoints; every call goes through one mock. */
function serve(
  overview = dayWithEntries(),
  { printReceipt, closing, dayReportPrint }: Served = {},
) {
  const base = serveClosing({
    overviews: [overview],
    ...(closing ? { close: (body) => closing(body) } : {}),
    closings: overview.day?.closingId ? [closingOf({ id: overview.day.closingId })] : [],
  });
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const path = new URL(url, "http://localhost").pathname;
    if (init?.method === "POST" && /\/transactions\/[^/]+\/receipt-prints$/.test(path)) {
      const [, transactionId] = /\/transactions\/([^/]+)\/receipt-prints$/.exec(path) ?? [];
      const body = JSON.parse(String(init.body)) as { printId: string };
      return Promise.resolve(
        printReceipt ? printReceipt(String(transactionId), body.printId) : json(200, printResult()),
      );
    }
    if (init?.method === "POST" && /\/closings\/[^/]+\/day-report-prints$/.test(path)) {
      const date = /\/closings\/([^/]+)\/day-report-prints$/.exec(path)?.[1] ?? "";
      return Promise.resolve(
        dayReportPrint ? dayReportPrint(date) : json(200, { outcome: "sent" }),
      );
    }
    return base(url, init);
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const posts = (fetchMock: ReturnType<typeof serve>, suffix: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      (init as RequestInit | undefined)?.method === "POST" &&
      new URL(String(url), "http://localhost").pathname.endsWith(suffix),
  );

const open = (path = `/kassa/${REGISTER_ID}/tagesabschluss`) => renderRoutes(routes, path, cashier);
const section = (name: RegExp) => screen.findByRole("button", { name });

beforeEach(() => setLayout(false));
afterEach(() => vi.unstubAllGlobals());

describe("print buttons in the review rows", () => {
  it("Belege: a quiet icon button per row, 'Beleg {Nr} drucken' for an original, 'Belegkopie {Nr} drucken' for a copy", async () => {
    const user = userEvent.setup();
    serve();
    open();
    await user.click(await section(/^Belege/));
    const table = screen.getByRole("table", { name: "Belege" });
    expect(within(table).getByRole("button", { name: "Belegkopie 4 drucken" })).toBeTruthy();
    expect(within(table).getByRole("button", { name: "Beleg 1 drucken" })).toBeTruthy();
    expect(
      within(table).getByRole("button", { name: "Beleg 1 drucken" }).getAttribute("title"),
    ).toBe("Beleg 1 drucken");
    // No text button in the rows.
    expect(within(table).queryByText("Beleg drucken")).toBeNull();
  });

  it("Einlagen and Entnahmen carry the buttons too", async () => {
    const user = userEvent.setup();
    serve();
    open();
    await user.click(await section(/^Einlagen/));
    await user.click(await section(/^Entnahmen/));
    expect(screen.getByRole("button", { name: "Belegkopie 2 drucken" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Beleg 3 drucken" })).toBeTruthy();
  });

  it("prints with a new printId and shows the outcome in the status bar", async () => {
    const user = userEvent.setup();
    const fetchMock = serve(dayWithEntries(), {
      printReceipt: () =>
        json(200, printResult({ fiscal: { status: "signed", receiptNumber: "KASSE1-1" } })),
    });
    open();
    await user.click(await section(/^Belege/));
    await user.click(screen.getByRole("button", { name: "Beleg 1 drucken" }));

    expect(await screen.findByText("Beleg KASSE1-1 gedruckt.")).toBeTruthy();
    const call = posts(fetchMock, "/receipt-prints")[0]!;
    expect(String(call[0])).toContain("/transactions/0195f6a0-0000-7000-8000-00000000b001/");
    expect(JSON.parse(String((call[1] as RequestInit).body)).printId).toMatch(/^[0-9a-f-]{36}$/);
  });

  it("a copy says 'Belegkopie gedruckt.'", async () => {
    const user = userEvent.setup();
    serve(dayWithEntries(), { printReceipt: () => json(200, printResult({ variant: "copy" })) });
    open();
    await user.click(await section(/^Belege/));
    await user.click(screen.getByRole("button", { name: "Belegkopie 4 drucken" }));
    expect(await screen.findByText("Belegkopie gedruckt.")).toBeTruthy();
  });

  it("names the register's Bondrucker in the error text (it was empty before)", async () => {
    const user = userEvent.setup();
    serve(dayWithEntries(), {
      printReceipt: () =>
        json(
          200,
          printResult({
            outcome: "failed",
            reason: "printerUnavailable",
            printerStatus: "switchedOff",
          }),
        ),
    });
    open();
    await user.click(await section(/^Belege/));
    await user.click(screen.getByRole("button", { name: "Beleg 1 drucken" }));
    const status = await screen.findByText(
      /Der Beleg wurde nicht gedruckt: Bondrucker „Bon 1“ ist/,
    );
    expect(status.textContent).not.toContain("„“");
  });

  it("works on an earlier day (datum in the address)", async () => {
    const user = userEvent.setup();
    const overview = dayWithEntries();
    overview.day = {
      ...overview.day!,
      date: "2026-11-13",
      status: "closed",
      closingId: CLOSING_ID,
    };
    const fetchMock = serve(overview);
    open(`/kassa/${REGISTER_ID}/tagesabschluss?datum=2026-11-13`);
    await user.click(await section(/^Belege/));
    await user.click(screen.getByRole("button", { name: "Beleg 1 drucken" }));
    await screen.findByText(/gedruckt\./);
    expect(posts(fetchMock, "/receipt-prints")).toHaveLength(1);
  });

  it("has no axe violations with the buttons shown", async () => {
    const user = userEvent.setup();
    serve();
    open();
    await user.click(await section(/^Belege/));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("the count step: Tagesbericht drucken", () => {
  const box = () => screen.getByRole("checkbox", { name: "Tagesbericht drucken" });

  it("is off, with its hint, and sends printReport when ticked", async () => {
    const user = userEvent.setup();
    const fetchMock = serve();
    open();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(user);
    expect((box() as HTMLInputElement).checked).toBe(false);
    expect(box().hasAttribute("disabled")).toBe(false);
    expect(screen.getByText(t("pos.closing.printReport.hint"))).toBeTruthy();

    await user.click(screen.getByRole("radio", { name: "Gesamtbetrag" }));
    await user.clear(screen.getByRole("textbox", { name: "Gezählter Betrag" }));
    await user.type(screen.getByRole("textbox", { name: "Gezählter Betrag" }), "165,60");
    await user.click(box());
    await user.click(screen.getByRole("button", { name: "Tag abschließen" }));

    await waitFor(() => expect(closeRequests(fetchMock)).toHaveLength(1));
    expect(closeRequests(fetchMock)[0]).toMatchObject({ counted: 165.6, printReport: true });
  });

  it("is off again on every visit of the count step", async () => {
    const user = userEvent.setup();
    serve();
    open();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(user);
    await user.click(box());
    expect((box() as HTMLInputElement).checked).toBe(true);
    await user.click(screen.getByRole("button", { name: "Zurück zur Übersicht" }));
    await goToCount(user);
    expect((box() as HTMLInputElement).checked).toBe(false);
  });

  it("is disabled with the hint when the register has no Bondrucker", async () => {
    const user = userEvent.setup();
    serve(dayWithEntries(REGISTER_1));
    open();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(user);
    expect(box().hasAttribute("disabled")).toBe(true);
    const hint = screen.getByText("Der Kassa ist kein Bondrucker zugeordnet.");
    expect(box().getAttribute("aria-describedby")).toContain(hint.id);
  });

  it("sends the non-zero denominations when counted by denomination", async () => {
    const user = userEvent.setup();
    const fetchMock = serve();
    open();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(user);
    await user.type(screen.getByRole("textbox", { name: "100 €" }), "1");
    await user.type(screen.getByRole("textbox", { name: "50 €" }), "1");
    await user.type(screen.getByRole("textbox", { name: "5 €" }), "3");
    await user.type(screen.getByRole("textbox", { name: "50 ct" }), "1");
    await user.type(screen.getByRole("textbox", { name: "10 ct" }), "1{Enter}");
    await user.click(screen.getByRole("button", { name: "Tag abschließen" }));

    await waitFor(() => expect(closeRequests(fetchMock)).toHaveLength(1));
    const body = closeRequests(fetchMock)[0]!;
    expect(body.counted).toBe(165.6);
    expect(body.printReport).toBeUndefined();
    expect(body.denominations).toEqual([
      { value: 100, count: 1 },
      { value: 50, count: 1 },
      { value: 5, count: 3 },
      { value: 0.5, count: 1 },
      { value: 0.1, count: 1 },
    ]);
  });

  it("has no axe violations", async () => {
    const user = userEvent.setup();
    serve();
    open();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(user);
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("the day report outcome", () => {
  const closeWith = (dayReport: unknown) => (body: unknown) =>
    json(201, {
      ...closingOf({ counted: (body as { counted: number }).counted }),
      dayReport,
    });

  async function closeCounted(user: ReturnType<typeof userEvent.setup>) {
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(user);
    await user.click(screen.getByRole("radio", { name: "Gesamtbetrag" }));
    await user.clear(screen.getByRole("textbox", { name: "Gezählter Betrag" }));
    await user.type(screen.getByRole("textbox", { name: "Gezählter Betrag" }), "165,60");
    await user.click(screen.getByRole("checkbox", { name: "Tagesbericht drucken" }));
    await user.click(screen.getByRole("button", { name: "Tag abschließen" }));
  }

  it("a printed report is named with the closing", async () => {
    const user = userEvent.setup();
    serve(dayWithEntries(), { closing: closeWith({ outcome: "sent" }) });
    const router = open();
    await closeCounted(user);
    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    const text = (router.state.location.state as { statusMessage: { text: string } }).statusMessage
      .text;
    expect(text).toBe("Tag 14.11.2026 abgeschlossen. Tagesbericht gedruckt.");
  });

  it("a failed report stays on the page with the reason and 'Tagesbericht drucken'", async () => {
    const user = userEvent.setup();
    const fetchMock = serve(dayWithEntries(), {
      closing: closeWith({ outcome: "failed", reason: "paperOut" }),
    });
    const router = open();
    await closeCounted(user);

    expect(
      await screen.findByText(/Der Tagesbericht wurde nicht gedruckt: kein Papier\./),
    ).toBeTruthy();
    expect(router.state.location.pathname).toBe("/kassa/" + REGISTER_ID + "/tagesabschluss");
    const status = screen.getByRole("alert");
    await user.click(within(status).getByRole("button", { name: "Tagesbericht drucken" }));
    expect(await screen.findByText("Tagesbericht gedruckt.")).toBeTruthy();
    expect(posts(fetchMock, "/day-report-prints")).toHaveLength(1);
    expect(String(posts(fetchMock, "/day-report-prints")[0]![0])).toContain(
      "/closings/2026-11-14/day-report-prints",
    );
  });
});

describe("a closed day", () => {
  function closedDay() {
    const overview = dayWithEntries();
    overview.day = { ...overview.day!, status: "closed", closingId: CLOSING_ID };
    return overview;
  }

  it("offers the outline action 'Tagesbericht drucken' and reports its outcome", async () => {
    const user = userEvent.setup();
    const fetchMock = serve(closedDay());
    open();
    const button = await screen.findByRole("button", { name: "Tagesbericht drucken" });
    await user.click(button);
    expect(await screen.findByText("Tagesbericht gedruckt.")).toBeTruthy();
    expect(posts(fetchMock, "/day-report-prints")).toHaveLength(1);
  });

  it("says why the report was not printed", async () => {
    const user = userEvent.setup();
    serve(closedDay(), {
      dayReportPrint: () => json(200, { outcome: "failed", reason: "printerUnavailable" }),
    });
    open();
    await user.click(await screen.findByRole("button", { name: "Tagesbericht drucken" }));
    expect(
      await screen.findByText(
        /Der Tagesbericht wurde nicht gedruckt: der Drucker ist nicht bereit\./,
      ),
    ).toBeTruthy();
  });

  it("has no axe violations", async () => {
    serve(closedDay());
    open();
    await screen.findByRole("button", { name: "Tagesbericht drucken" });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
