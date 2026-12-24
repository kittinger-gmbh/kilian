// Feature 012 (T103): the danger zone "Außer Betrieb nehmen" (stop receipt behind a typed-name dialog) and step 6 "Kassa in
// FinanzOnline abmelden" after the stop. Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Admin: Kassa ›
// Fiskalisierung", section "Außer Betrieb nehmen"; design-guidelines.md section 3v ("Danger zone").
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { FiscalGuide } from "../../../src/sections/admin/registers/fiscal/FiscalGuide";
import { FiscalRetire } from "../../../src/sections/admin/registers/fiscal/FiscalRetire";
import type { RegisterFiscal } from "../../../src/sections/admin/registers/fiscal/useRegisterFiscal";
import { json, renderWithAuth } from "../pos/posTestUtils";

const id = "r1";
const NAME = "Kasse 1";
const RETIRE = "Kassa außer Betrieb nehmen (Schlussbeleg)";
const CONFIRM = "Schlussbeleg erstellen";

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

const body = (call: unknown[] | undefined) => JSON.parse(String((call?.[1] as RequestInit).body));

const receiptPath = `/api/registers/${id}/special-receipts`;

/** A refusal (409) with its code, as the server answers it. */
const problem = (status: number, code: string) =>
  new Response(JSON.stringify({ code }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

const stopResult = {
  transactionId: "t-stop",
  number: 12,
  kind: "stop",
  fiscal: { status: "signed", receiptNumber: "KASSA-12" },
  receiptPrint: { id: "p12", outcome: "queued" },
};

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Außer Betrieb nehmen (danger zone)", () => {
  it("opens a typed-name dialog and keeps its confirm disabled until the name of the Kassa matches", async () => {
    renderWithAuth(
      <FiscalRetire
        registerId={id}
        name={NAME}
        fiscal={fiscal()}
        onRecorded={vi.fn()}
        onMessage={vi.fn()}
      />,
    );
    const user = userEvent.setup();

    expect(screen.getByRole("heading", { level: 2, name: "Außer Betrieb nehmen" })).toBeTruthy();
    await user.click(screen.getByRole("button", { name: RETIRE }));

    const dialog = within(await screen.findByRole("alertdialog"));
    expect(
      dialog.getByRole("heading", { name: "Kassa endgültig außer Betrieb nehmen?" }),
    ).toBeTruthy();
    expect(
      dialog.getByText(
        "Der Schlussbeleg kann nicht rückgängig gemacht werden. Danach kann diese Kassa nie wieder Belege signieren.",
      ),
    ).toBeTruthy();
    const confirm = dialog.getByRole("button", { name: CONFIRM }) as HTMLButtonElement;
    expect(confirm.disabled).toBe(true);

    const field = dialog.getByLabelText("Zur Bestätigung den Namen der Kassa eingeben");
    await user.type(field, "Kasse");
    expect(confirm.disabled).toBe(true);
    await user.type(field, " 1");
    expect(confirm.disabled).toBe(false);
  });

  it("records the stop receipt with the typed name and hands it to the tab", async () => {
    serve((method, path) =>
      method === "POST" && path === receiptPath ? json(201, stopResult) : undefined,
    );
    const onRecorded = vi.fn();
    renderWithAuth(
      <FiscalRetire
        registerId={id}
        name={NAME}
        fiscal={fiscal()}
        onRecorded={onRecorded}
        onMessage={vi.fn()}
      />,
    );
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: RETIRE }));
    const dialog = within(await screen.findByRole("alertdialog"));
    await user.type(dialog.getByLabelText("Zur Bestätigung den Namen der Kassa eingeben"), NAME);
    await user.click(dialog.getByRole("button", { name: CONFIRM }));

    await waitFor(() => expect(onRecorded).toHaveBeenCalledTimes(1));
    expect(onRecorded).toHaveBeenCalledWith(expect.objectContaining({ transactionId: "t-stop" }));
    const sent = body(calls("POST", receiptPath)[0]);
    expect(sent).toMatchObject({ kind: "stop", confirmation: NAME });
    expect(typeof sent.id).toBe("string");
  });

  it("closes the dialog and reports a refusal that needs the day closed first", async () => {
    serve((method, path) =>
      method === "POST" && path === receiptPath ? problem(409, "dayOpen") : undefined,
    );
    const onMessage = vi.fn();
    const onRecorded = vi.fn();
    renderWithAuth(
      <FiscalRetire
        registerId={id}
        name={NAME}
        fiscal={fiscal()}
        onRecorded={onRecorded}
        onMessage={onMessage}
      />,
    );
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: RETIRE }));
    const dialog = within(await screen.findByRole("alertdialog"));
    await user.type(dialog.getByLabelText("Zur Bestätigung den Namen der Kassa eingeben"), NAME);
    await user.click(dialog.getByRole("button", { name: CONFIRM }));

    await waitFor(() =>
      expect(onMessage).toHaveBeenCalledWith({
        tone: "error",
        text: "Bitte zuerst den Kassentag abschließen.",
      }),
    );
    expect(onRecorded).not.toHaveBeenCalled();
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("does nothing on cancel and sends no request", async () => {
    serve(() => undefined);
    renderWithAuth(
      <FiscalRetire
        registerId={id}
        name={NAME}
        fiscal={fiscal()}
        onRecorded={vi.fn()}
        onMessage={vi.fn()}
      />,
    );
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: RETIRE }));
    const dialog = within(await screen.findByRole("alertdialog"));
    await user.click(dialog.getByRole("button", { name: "Abbrechen" }));

    expect(calls("POST", receiptPath)).toHaveLength(0);
  });

  it("is not offered once the Kassa is stopped or not fiscalized", () => {
    const { unmount } = renderWithAuth(
      <FiscalRetire
        registerId={id}
        name={NAME}
        fiscal={fiscal({ status: "stopped" })}
        onRecorded={vi.fn()}
        onMessage={vi.fn()}
      />,
    );
    expect(screen.queryByRole("button", { name: RETIRE })).toBeNull();
    unmount();

    renderWithAuth(
      <FiscalRetire
        registerId={id}
        name={NAME}
        fiscal={fiscal({ status: "notFiscalized" })}
        onRecorded={vi.fn()}
        onMessage={vi.fn()}
      />,
    );
    expect(screen.queryByRole("button", { name: RETIRE })).toBeNull();
  });
});

describe("step 6 after the stop", () => {
  it("appears once the Kassa is stopped and marks the deregistration as done", async () => {
    serve((method, path) =>
      method === "PUT" && path === `/api/registers/${id}/fiscal/steps/fonDeregistered`
        ? json(200, fiscal({ status: "stopped" }))
        : undefined,
    );
    renderWithAuth(
      <FiscalGuide
        registerId={id}
        fiscal={fiscal({ status: "stopped" })}
        settings={null}
        etag='"4"'
        printing={false}
        onChanged={vi.fn()}
        onMessage={vi.fn()}
        onCopy={vi.fn()}
        onStartReceipt={vi.fn()}
      />,
    );
    const user = userEvent.setup();

    const heading = screen.getByRole("heading", {
      level: 3,
      name: "Kassa in FinanzOnline abmelden",
    });
    await user.click(
      within(heading.closest("li") as HTMLElement).getByRole("button", {
        name: "Als erledigt markieren",
      }),
    );

    await waitFor(() =>
      expect(calls("PUT", `/api/registers/${id}/fiscal/steps/fonDeregistered`)).toHaveLength(1),
    );
  });

  it("is not offered before the Kassa is stopped", () => {
    renderWithAuth(
      <FiscalGuide
        registerId={id}
        fiscal={fiscal()}
        settings={null}
        etag='"4"'
        printing={false}
        onChanged={vi.fn()}
        onMessage={vi.fn()}
        onCopy={vi.fn()}
        onStartReceipt={vi.fn()}
      />,
    );

    expect(
      screen.queryByRole("heading", { level: 3, name: "Kassa in FinanzOnline abmelden" }),
    ).toBeNull();
  });
});
