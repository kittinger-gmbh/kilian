// Feature 012 (T109): the table "Sonderbelege" of the Fiskalisierung tab (spec FR-004): Nr., Zeit, Art, Belegnummer, Signatur,
// Druck and the print icon button of the review rows; filter Von/Bis (default: the current month); pages of 50; empty text.
// Contract: ui-routes.md "Admin: Kassa › Fiskalisierung" and openapi `listSpecialReceipts`, `printReceipt`.
import { useState } from "react";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { StatusBar, type StatusMessage } from "../../../src/components/StatusBar";
import { SpecialReceiptsTable } from "../../../src/sections/admin/registers/fiscal/SpecialReceiptsTable";
import { json, printResult, renderWithAuth } from "../pos/posTestUtils";

const id = "r1";
const PATH = `/api/registers/${id}/fiscal/special-receipts`;
const tx = (n: number) => `0195f6a0-0000-7000-8000-0000000000${String(n).padStart(2, "0")}`;

type Row = Record<string, unknown>;
const row = (over: Row): Row => ({
  transactionId: tx(Number(over.number)),
  number: 1,
  kind: "start",
  recordedAt: new Date(2026, 11, 2, 9, 30).toISOString(),
  fiscal: { status: "signed", receiptNumber: "KASSA-1" },
  print: { status: "notPrinted", copies: 0 },
  ...over,
});

const rows: Row[] = [
  row({ number: 1, kind: "start", fiscal: { status: "signed", receiptNumber: "KASSA-1" } }),
  row({
    number: 2,
    kind: "null",
    fiscal: {
      status: "signedLate",
      receiptNumber: "KASSA-2",
      signedAt: new Date(2026, 11, 3, 10, 5).toISOString(),
    },
    print: { status: "printed", copies: 1 },
  }),
  row({ number: 3, kind: "monthly", fiscal: { status: "pending", receiptNumber: null } }),
  row({ number: 4, kind: "yearly", fiscal: { status: "deviceFailed", receiptNumber: "KASSA-4" } }),
  row({ number: 5, kind: "stop", fiscal: { status: "signed", receiptNumber: "KASSA-5" } }),
];

const fetchMock = vi.fn();
let list: (query: URLSearchParams) => Response;
let printAnswer: (transactionId: string) => Response;

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost");
    const method = init?.method ?? "GET";
    if (method === "GET" && url.pathname === PATH) return Promise.resolve(list(url.searchParams));
    const print = /\/transactions\/([^/]+)\/receipt-prints$/.exec(url.pathname);
    if (method === "POST" && print) return Promise.resolve(printAnswer(print[1] ?? ""));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
}

const requests = () =>
  fetchMock.mock.calls
    .filter(([input]) => new URL(String(input), "http://localhost").pathname === PATH)
    .map(([input]) => new URL(String(input), "http://localhost").searchParams);

function Host() {
  const [message, setMessage] = useState<StatusMessage | null>(null);
  return (
    <>
      <SpecialReceiptsTable registerId={id} printerName="Bon 1" onMessage={setMessage} />
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </>
  );
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"], now: new Date(2026, 11, 4, 12, 0) });
  list = () => json(200, { items: rows, total: rows.length });
  printAnswer = () => json(200, printResult());
  serve();
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  fetchMock.mockReset();
});

describe("Sonderbelege table", () => {
  it("lists the special receipts with Nr., Zeit, Art, Belegnummer, Signatur and Druck", async () => {
    renderWithAuth(<Host />);
    const table = await screen.findByRole("table", { name: "Sonderbelege" });
    const headers = within(table)
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers.slice(0, 6)).toEqual(["Nr.", "Zeit", "Art", "Belegnummer", "Signatur", "Druck"]);

    const bodyRows = within(table).getAllByRole("row").slice(1);
    expect(bodyRows).toHaveLength(5);
    const cells = (i: number) =>
      within(bodyRows[i]!)
        .getAllByRole("cell")
        .map((c) => c.textContent);
    expect(cells(0)).toEqual(
      expect.arrayContaining(["1", "Startbeleg", "KASSA-1", "Signiert", "Nicht gedruckt"]),
    );
    expect(cells(1)).toEqual(expect.arrayContaining(["Nullbeleg", "KASSA-2", "Gedruckt"]));
    expect(cells(1).join(" ")).toContain("Nachsigniert am 03.12.2026");
    expect(cells(2)).toEqual(expect.arrayContaining(["Monatsbeleg", "–", "Signatur ausstehend"]));
    expect(cells(3)).toEqual(
      expect.arrayContaining(["Jahresbeleg", "Sicherheitseinrichtung ausgefallen"]),
    );
    expect(cells(4)).toEqual(expect.arrayContaining(["Schlussbeleg"]));
  });

  it("asks for the current month by default and for the chosen period after a change", async () => {
    const user = userEvent.setup({ advanceTimers: () => {} });
    renderWithAuth(<Host />);
    await screen.findByRole("table", { name: "Sonderbelege" });
    expect((screen.getByLabelText("Von") as HTMLInputElement).value).toBe("2026-12-01");
    expect((screen.getByLabelText("Bis") as HTMLInputElement).value).toBe("2026-12-31");
    expect(requests()[0]!.get("from")).toBe("2026-12-01");
    expect(requests()[0]!.get("to")).toBe("2026-12-31");

    const from = screen.getByLabelText("Von");
    await user.clear(from);
    await user.type(from, "2026-11-01");
    await waitFor(() => expect(requests().at(-1)!.get("from")).toBe("2026-11-01"));
    expect(requests().at(-1)!.get("page")).toBe("1");
  });

  it("shows 'Keine Sonderbelege im Zeitraum.' for an empty period", async () => {
    list = () => json(200, { items: [], total: 0 });
    renderWithAuth(<Host />);
    expect(await screen.findByText("Keine Sonderbelege im Zeitraum.")).toBeTruthy();
    expect(screen.queryByRole("table", { name: "Sonderbelege" })).toBeNull();
  });

  it("pages of 50: the page bar asks for the next page", async () => {
    const user = userEvent.setup({ advanceTimers: () => {} });
    list = (query) =>
      json(200, { items: query.get("page") === "2" ? [rows[4]] : rows.slice(0, 4), total: 120 });
    renderWithAuth(<Host />);
    await screen.findByRole("table", { name: "Sonderbelege" });
    const nav = screen.getByRole("navigation", { name: "Seitennavigation" });
    await user.click(within(nav).getByRole("button", { name: "2" }));
    await waitFor(() => expect(requests().at(-1)!.get("page")).toBe("2"));
    expect(await screen.findByText("Schlussbeleg")).toBeTruthy();
  });

  it("print buttons: 'Beleg {Nr} drucken' for an original, 'Belegkopie {Nr} drucken' for a copy", async () => {
    renderWithAuth(<Host />);
    const table = await screen.findByRole("table", { name: "Sonderbelege" });
    expect(within(table).getByRole("button", { name: "Beleg 1 drucken" })).toBeTruthy();
    expect(within(table).getByRole("button", { name: "Belegkopie 2 drucken" })).toBeTruthy();
    expect(
      within(table).getByRole("button", { name: "Beleg 3 drucken" }).getAttribute("title"),
    ).toBe("Beleg 3 drucken");
  });

  it("prints the receipt and reports the outcome in the status bar", async () => {
    const user = userEvent.setup({ advanceTimers: () => {} });
    printAnswer = () =>
      json(200, printResult({ fiscal: { status: "signed", receiptNumber: "KASSA-1" } }));
    renderWithAuth(<Host />);
    await user.click(await screen.findByRole("button", { name: "Beleg 1 drucken" }));
    expect(await screen.findByText("Beleg KASSA-1 gedruckt.")).toBeTruthy();
    const post = fetchMock.mock.calls.find(([, init]) => (init as RequestInit)?.method === "POST")!;
    expect(String(post[0])).toContain(`/transactions/${tx(1)}/receipt-prints`);
  });

  it("names the printer in the error text", async () => {
    const user = userEvent.setup({ advanceTimers: () => {} });
    printAnswer = () =>
      json(
        200,
        printResult({
          outcome: "failed",
          reason: "printerUnavailable",
          printerStatus: "switchedOff",
        }),
      );
    renderWithAuth(<Host />);
    await user.click(await screen.findByRole("button", { name: "Beleg 1 drucken" }));
    expect(await screen.findByText(/Bondrucker „Bon 1“ ist/)).toBeTruthy();
  });

  it("has no axe violations", async () => {
    renderWithAuth(<Host />);
    await screen.findByRole("table", { name: "Sonderbelege" });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
