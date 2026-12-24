// Feature 012 (T125, variant B): section "DEP-Export" of the Fiskalisierung tab: the export is made in the fiskaltrust portal,
// the period is marked as exported, past markings are listed. Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md
// "Admin: Kassa › Fiskalisierung", "DEP-Export".
import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import {
  FiscalExports,
  defaultPeriod,
} from "../../../src/sections/admin/registers/fiscal/FiscalExports";
import type {
  FiscalExport,
  RegisterFiscal,
} from "../../../src/sections/admin/registers/fiscal/useRegisterFiscal";
import { json, renderWithAuth } from "../pos/posTestUtils";

const id = "r1";
const EXPORT_ID = "0195f6a0-0000-7000-8000-0000000000e1";
const OLD_ID = "0195f6a0-0000-7000-8000-0000000000e0";
const REQUESTED = { at: "2026-12-01T09:00:00Z", by: "Erika Muster" };

const exportOf = (over: Partial<FiscalExport> = {}): FiscalExport => ({
  id: EXPORT_ID,
  from: "2026-07-01",
  to: "2026-09-30",
  status: "externalPortal",
  requested: REQUESTED,
  contentAvailable: false,
  ...over,
});

const fiscal = (over: Partial<RegisterFiscal> = {}): RegisterFiscal =>
  ({
    status: "inOperation",
    queueId: "a1b2c3d4-0000-4000-8000-000000000001",
    cashBoxIdentification: "KASSA-0001",
    pendingCount: 0,
    steps: {
      scuRegistered: null,
      fonRegistered: null,
      startReceiptChecked: null,
      fonDeregistered: null,
    },
    outages: [],
    exports: [],
    warnings: [],
    ...over,
  }) as RegisterFiscal;

const fetchMock = vi.fn();
function serve(answer: (method: string, path: string) => Response | undefined) {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const path = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    return Promise.resolve(answer(method, path) ?? new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
}

const calls = (method: string, path: string) =>
  fetchMock.mock.calls.filter(
    ([input, init]) =>
      ((init as RequestInit | undefined)?.method ?? "GET") === method &&
      new URL(String(input), "http://localhost").pathname === path,
  );

const donePath = `/api/registers/${id}/fiscal/exports/done`;

/** A refusal (409) with its code, as the server answers it. */
const problem = (status: number, code: string) =>
  new Response(JSON.stringify({ code }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

function render(state: RegisterFiscal, onChanged = vi.fn(), onMessage = vi.fn()) {
  const view = renderWithAuth(
    <FiscalExports registerId={id} fiscal={state} onChanged={onChanged} onMessage={onMessage} />,
  );
  return { onChanged, onMessage, ...view };
}

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe("defaultPeriod", () => {
  const today = new Date(2026, 11, 4);

  it("starts the day after the latest marked period", () => {
    expect(
      defaultPeriod(
        {
          exports: [
            exportOf({ id: OLD_ID, from: "2026-01-01", to: "2026-06-30" }),
            exportOf({ from: "2026-07-01", to: "2026-09-30" }),
          ],
          startReceipt: null,
        },
        today,
      ),
    ).toEqual({ from: "2026-10-01", to: "2026-12-04" });
  });

  it("starts on the day of the start receipt when nothing was marked", () => {
    expect(
      defaultPeriod(
        {
          exports: [],
          startReceipt: {
            transactionId: "t",
            receiptNumber: "1",
            recordedAt: "2026-03-15T09:00:00",
            checked: null,
          },
        },
        today,
      ),
    ).toEqual({ from: "2026-03-15", to: "2026-12-04" });
  });

  it("is today alone without a marking and a start receipt", () => {
    expect(defaultPeriod({ exports: [], startReceipt: null }, today)).toEqual({
      from: "2026-12-04",
      to: "2026-12-04",
    });
  });
});

describe("DEP-Export (Fiskalisierung tab)", () => {
  it("explains the portal export, links the portal in a new tab and offers no download", () => {
    render(fiscal());

    expect(screen.getByText("Der DEP-Export wird im fiskaltrust-Portal erstellt.")).toBeTruthy();
    const link = screen.getByRole("link", { name: /fiskaltrust-Portal öffnen/ });
    expect(link.getAttribute("href")).toBe("https://portal.fiskaltrust.eu");
    expect(link.getAttribute("target")).toBe("_blank");
    expect(link.getAttribute("rel")).toContain("noopener");
    expect(screen.queryByRole("button", { name: "Exportieren" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Herunterladen" })).toBeNull();
  });

  it("defaults Von to the day after the last marking and Bis to today", () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 11, 4, 10, 0));
    render(fiscal({ exports: [exportOf()] }));

    expect((screen.getByLabelText("Von") as HTMLInputElement).value).toBe("2026-10-01");
    expect((screen.getByLabelText("Bis") as HTMLInputElement).value).toBe("2026-12-04");
  });

  it("marks the period as exported and reloads the tab", async () => {
    serve((method, path) =>
      method === "POST" && path === donePath ? json(201, exportOf()) : undefined,
    );
    const { onChanged, onMessage } = render(fiscal({ exports: [exportOf({ to: "2026-06-30" })] }));
    const user = userEvent.setup();

    fireEvent.change(screen.getByLabelText("Von"), { target: { value: "2026-07-01" } });
    fireEvent.change(screen.getByLabelText("Bis"), { target: { value: "2026-09-30" } });
    await user.click(screen.getByRole("button", { name: "Als exportiert markieren" }));

    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    expect(JSON.parse(String((calls("POST", donePath)[0]?.[1] as RequestInit).body))).toEqual({
      from: "2026-07-01",
      to: "2026-09-30",
    });
    expect(onMessage).toHaveBeenCalledWith({
      tone: "success",
      text: "Der DEP-Export wurde als erstellt markiert.",
    });
  });

  it("lists the past markings with period, who and when, and the status", () => {
    render(fiscal({ exports: [exportOf({ id: OLD_ID })] }));

    const table = screen.getByRole("table", { name: "Bisherige Exporte" });
    expect(within(table).getByText("01.07.2026 – 30.09.2026")).toBeTruthy();
    expect(within(table).getByText("Erika Muster")).toBeTruthy();
    expect(within(table).getByText("Im Portal erstellt")).toBeTruthy();
  });

  it.each([
    [
      "exportRange",
      "Der Zeitraum ist zu lang. Bitte höchstens 400 Tage auf einmal als exportiert markieren.",
    ],
    [
      "notFiscalized",
      "Die Kassa ist noch nicht fiskalisiert. Bitte zuerst die Queue verbinden und den Startbeleg erstellen.",
    ],
  ])("reports the refusal %s in the status bar", async (code, text) => {
    serve((method, path) =>
      method === "POST" && path === donePath ? problem(409, code) : undefined,
    );
    const { onMessage, onChanged } = render(fiscal());
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: "Als exportiert markieren" }));

    await waitFor(() => expect(onMessage).toHaveBeenCalledWith({ tone: "error", text }));
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("reports any other failure generically", async () => {
    serve((method, path) =>
      method === "POST" && path === donePath ? new Response(null, { status: 500 }) : undefined,
    );
    const { onMessage } = render(fiscal());
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: "Als exportiert markieren" }));

    await waitFor(() =>
      expect(onMessage).toHaveBeenCalledWith(expect.objectContaining({ tone: "error" })),
    );
  });

  it("has no axe violations", async () => {
    const { container } = render(fiscal({ exports: [exportOf()] }));
    expect((await axe(container)).violations).toEqual([]);
  });
});
