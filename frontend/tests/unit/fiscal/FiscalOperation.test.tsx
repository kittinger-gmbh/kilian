// Feature 012 (T094): section "Betrieb" of the Fiskalisierung tab: "Nullbeleg erstellen" (with the device failure
// "Nullbeleg erstellen (Ausfall beenden)"), the outage table with "Als gemeldet markieren" and the print follow-up
// through the tab. Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Admin: Kassa › Fiskalisierung",
// section "Betrieb" and openapi.yaml (markOutageReported).
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { FiscalOperation } from "../../../src/sections/admin/registers/fiscal/FiscalOperation";
import type {
  FiscalOutage,
  RegisterFiscal,
} from "../../../src/sections/admin/registers/fiscal/useRegisterFiscal";
import { json, renderWithAuth } from "../pos/posTestUtils";

const id = "r1";
const OUTAGE_ID = "0195f6a0-0000-7000-8000-0000000000f1";
const SINCE = new Date(2026, 11, 2, 8, 30).toISOString();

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

const outage: FiscalOutage = {
  id: OUTAGE_ID,
  kind: "deviceFailed",
  startedAt: SINCE,
  endedAt: null,
  affectedCount: 3,
};

const fetchMock = vi.fn();
function serve(answer: (method: string, path: string) => Response | undefined = () => undefined) {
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

function render(
  state: RegisterFiscal,
  handlers: { onChanged?: () => void; onRecorded?: () => void } = {},
) {
  const onChanged = handlers.onChanged ?? vi.fn();
  const onRecorded = handlers.onRecorded ?? vi.fn();
  renderWithAuth(
    <FiscalOperation
      registerId={id}
      fiscal={state}
      onChanged={onChanged}
      onMessage={vi.fn()}
      onRecorded={onRecorded}
    />,
  );
  return { onChanged, onRecorded };
}

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Betrieb (Fiskalisierung tab)", () => {
  it("offers 'Nullbeleg erstellen' and records it, then hands the receipt to the tab", async () => {
    serve((method, path) =>
      method === "POST" && path === `/api/registers/${id}/special-receipts`
        ? json(201, {
            transactionId: "t9",
            number: 9,
            kind: "null",
            fiscal: { status: "signed", receiptNumber: "KASSA-9" },
            receiptPrint: { id: "p9", outcome: "queued" },
            endedOutage: false,
          })
        : undefined,
    );
    const { onRecorded } = render(fiscal());
    const user = userEvent.setup();

    expect(screen.getByRole("heading", { level: 2, name: "Betrieb" })).toBeTruthy();
    await user.click(screen.getByRole("button", { name: "Nullbeleg erstellen" }));
    // The page's button and the dialog's confirm share the name; the dialog's comes last in the DOM.
    const named = await screen.findAllByRole("button", { name: "Nullbeleg erstellen" });
    await user.click(named[named.length - 1] as HTMLElement);

    await waitFor(() => expect(onRecorded).toHaveBeenCalledTimes(1));
    expect(onRecorded).toHaveBeenCalledWith(expect.objectContaining({ transactionId: "t9" }));
  });

  it("names the open device failure 'Nullbeleg erstellen (Ausfall beenden)'", () => {
    render(fiscal({ outages: [outage] }));

    expect(
      screen.getByRole("button", { name: "Nullbeleg erstellen (Ausfall beenden)" }),
    ).toBeTruthy();
  });

  it("lists the outages with kind, count and 'Als gemeldet markieren', which stamps the outage", async () => {
    serve((method, path) =>
      method === "PUT" && path === `/api/registers/${id}/fiscal/outages/${OUTAGE_ID}/reported`
        ? json(
            200,
            fiscal({ outages: [{ ...outage, reported: { at: SINCE, by: "Erika Muster" } }] }),
          )
        : undefined,
    );
    const { onChanged } = render(fiscal({ outages: [outage] }));
    const user = userEvent.setup();

    const table = screen.getByRole("table", { name: "Ausfälle" });
    const row = within(table).getAllByRole("row")[1] as HTMLElement;
    expect(within(row).getByText("Signatureinheit ausgefallen")).toBeTruthy();
    expect(within(row).getByText("3")).toBeTruthy();

    await user.click(within(row).getByRole("button", { name: "Als gemeldet markieren" }));

    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
    expect(calls("PUT", `/api/registers/${id}/fiscal/outages/${OUTAGE_ID}/reported`)).toHaveLength(
      1,
    );
  });

  it("shows the reporting stamp instead of the button once an outage is reported", () => {
    render(
      fiscal({
        outages: [
          { ...outage, kind: "middlewareUnreachable", reported: { at: SINCE, by: "Erika Muster" } },
        ],
      }),
    );

    const table = screen.getByRole("table", { name: "Ausfälle" });
    expect(within(table).getByText("fiskaltrust nicht erreichbar")).toBeTruthy();
    expect(within(table).queryByRole("button", { name: "Als gemeldet markieren" })).toBeNull();
  });
});
