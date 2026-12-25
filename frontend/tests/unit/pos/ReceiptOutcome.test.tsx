// Feature 012 (T073): following a receipt print in the status bar (research R23, ui-routes.md "After „Verkauf abschließen“").
// The hook polls `getReceiptPrint` every 500 ms for at most 25 s and shows each outcome as text; "Beleg drucken" starts a print.
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { StatusBar } from "../../../src/components/StatusBar";
import { receiptStatusMessage } from "../../../src/sections/pos/ReceiptOutcome";
import { useReceiptPrint } from "../../../src/sections/pos/useReceiptPrint";
import { REGISTER_ID, json, printResult, renderWithAuth, servePos } from "./posTestUtils";
import { settle, tick } from "./cardTestUtils";

const TX = "0195f6a0-0000-7000-8000-0000000000aa";
const PRINT = "0195f6a0-0000-7000-8000-0000000000bb";
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function Harness({ lead, successText }: { lead?: string; successText?: string }) {
  const receipt = useReceiptPrint(REGISTER_ID, "Bon Laden");
  return (
    <main>
      <button
        type="button"
        onClick={() => receipt.follow({ transactionId: TX, printId: PRINT, lead, successText })}
      >
        folgen
      </button>
      <StatusBar
        message={receiptStatusMessage(receipt.state, (id) => void receipt.reprint(id))}
        onDismiss={receipt.dismiss}
      />
    </main>
  );
}

const printPolls = (fetchMock: ReturnType<typeof servePos>) =>
  fetchMock.mock.calls.filter(
    ([url, init]) => String(url).includes("/receipt-prints/") && (init?.method ?? "GET") === "GET",
  ).length;

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

async function start(
  answer: (n: number) => Record<string, unknown>,
  extra: Partial<Parameters<typeof servePos>[0]> = {},
  lead?: string,
  successText?: string,
) {
  let polls = 0;
  const fetchMock = servePos({
    receiptPrint: () => json(200, answer(polls++)),
    ...extra,
  });
  const view = renderWithAuth(<Harness lead={lead} successText={successText} />);
  const user = userEvent.setup({ delay: null, advanceTimers: vi.advanceTimersByTime });
  await user.click(screen.getByRole("button", { name: "folgen" }));
  await settle();
  return { fetchMock, user, view };
}

const text = () => document.body.textContent ?? "";

describe("following a receipt print", () => {
  it("shows the sale text and 'Beleg wird gedruckt …' while queued, polling every 500 ms", async () => {
    const { fetchMock } = await start(
      () => printResult({ outcome: "queued" }),
      {},
      "Verkauf 2 über 9,90 € abgeschlossen.",
    );
    expect(text()).toContain("Verkauf 2 über 9,90 € abgeschlossen. Beleg wird gedruckt …");
    const first = printPolls(fetchMock);
    await tick(1_500);
    expect(printPolls(fetchMock) - first).toBe(3);
  });

  it("ends with 'Beleg {Nummer} gedruckt.' and stops polling", async () => {
    const { fetchMock } = await start((n) =>
      n < 2 ? printResult({ outcome: "pending" }) : printResult(),
    );
    await tick(1_000);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
    expect(text()).not.toContain("Beleg wird gedruckt");
    const polls = printPolls(fetchMock);
    await tick(5_000);
    expect(printPolls(fetchMock)).toBe(polls);
  });

  it("ends a null receipt with its own success text 'Nullbeleg {Nummer} gedruckt.'", async () => {
    await start(
      () => printResult(),
      {},
      "Nullbeleg erstellen wird gedruckt.",
      "Nullbeleg KASSE1-7 gedruckt.",
    );
    await tick(1_000);
    expect(text()).toContain("Nullbeleg KASSE1-7 gedruckt.");
    expect(text()).not.toContain("Beleg KASSE1-7 gedruckt.");
  });

  it("keeps the generic text of a receipt when no success text is given", async () => {
    await start(() => printResult());
    await tick(1_000);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
  });

  it("tells the outage original with its Zweitschrift", async () => {
    await start(() =>
      printResult({ variant: "outageOriginal", duplicateOutcome: { outcome: "sent" } }),
    );
    expect(text()).toContain(
      "Ausfallbeleg und Zweitschrift gedruckt. Bitte die Zweitschrift aufbewahren.",
    );
  });

  it("tells a copy", async () => {
    await start(() => printResult({ variant: "copy" }));
    expect(text()).toContain("Belegkopie gedruckt.");
  });

  it.each([
    [
      { outcome: "failed", reason: "printerUnavailable", printerStatus: "notConnected" },
      "Der Beleg wurde nicht gedruckt: Bondrucker „Bon Laden“ ist nicht verbunden.",
    ],
    [
      { outcome: "failed", reason: "printerUnavailable", printerStatus: "noLabels" },
      "Bondrucker „Bon Laden“ ist ohne Papier.",
    ],
    [
      { outcome: "failed", reason: "printerOffline" },
      "Der Beleg wurde nicht gedruckt: Drucker ist nicht bereit.",
    ],
    [{ outcome: "failed", reason: "paperOut" }, "Der Beleg wurde nicht gedruckt: kein Papier."],
    [{ outcome: "unknown" }, "Unklar, ob der Beleg gedruckt wurde. Bitte am Drucker prüfen."],
    [{ outcome: "failed", reason: "expired" }, "Der Beleg wurde nicht gedruckt."],
  ])("shows the error for %j with the action 'Beleg drucken'", async (over, expected) => {
    await start(() => printResult(over));
    expect(text()).toContain(expected);
    expect(screen.getByRole("button", { name: "Beleg drucken" })).toBeTruthy();
    expect(screen.getByRole("alert").textContent).toContain(expected);
  });

  it("gives up after 25 s and reports it as unclear", async () => {
    const { fetchMock } = await start(() => printResult({ outcome: "pending" }));
    // The success-toned "Beleg wird gedruckt …" leaves the status bar after 6 s; the print is still followed.
    await tick(24_000);
    expect(text()).not.toContain("Unklar");
    expect(printPolls(fetchMock)).toBeGreaterThan(40);
    await tick(2_000);
    expect(text()).toContain("Unklar, ob der Beleg gedruckt wurde.");
    const polls = printPolls(fetchMock);
    await tick(5_000);
    expect(printPolls(fetchMock)).toBe(polls);
  });

  it("keeps polling after a failed request", async () => {
    let calls = 0;
    await start(() => printResult(), {
      receiptPrint: () =>
        calls++ === 0 ? new Response(null, { status: 500 }) : json(200, printResult()),
    });
    await tick(1_000);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
  });

  it("'Beleg drucken' posts a new print id and follows its outcome", async () => {
    const printed: string[] = [];
    const { user } = await start(() => printResult({ outcome: "failed", reason: "paperOut" }));
    let answers = 0;
    // After the click the print is queued and the follow-up poll answers with the sent original.
    vi.stubGlobal(
      "fetch",
      vi.fn((url: string, init?: RequestInit) => {
        if ((init?.method ?? "GET") === "POST") {
          printed.push(JSON.parse(String(init?.body)).printId as string);
          return Promise.resolve(json(200, printResult({ outcome: "queued" })));
        }
        answers += 1;
        return Promise.resolve(json(200, printResult()));
      }),
    );
    await user.click(screen.getByRole("button", { name: "Beleg drucken" }));
    await settle();
    expect(printed).toHaveLength(1);
    expect(printed[0]).toMatch(UUID);
    expect(printed[0]).not.toBe(PRINT);
    await tick(1_000);
    expect(answers).toBeGreaterThan(0);
    expect(text()).toContain("Beleg KASSE1-7 gedruckt.");
  });

  it("has no axe violations in the error state", async () => {
    const { view } = await start(() => printResult({ outcome: "failed", reason: "paperOut" }));
    expect((await axe(view.container)).violations).toEqual([]);
  });
});
