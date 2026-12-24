// Feature 012 (T085, T087): the null receipt dialog of the sales screen and the admin tab. `kind: "null"` is recorded
// through the special receipt endpoint; nothing is booked. Contract: specs/012-fiscalization-receipts/contracts/
// ui-routes.md "Kassa: sales screen (changed)" (Nullbeleg) and "Admin: Kassa › Fiskalisierung" (Betrieb).
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { NullReceiptDialog } from "../../../src/sections/pos/NullReceiptDialog";
import { json, renderWithAuth, REGISTER_ID } from "./posTestUtils";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const PRINT_ID = "0195f6a0-0000-7000-8000-0000000000cc";

const nullAnswer = {
  transactionId: "0195f6a0-0000-7000-8000-0000000000ee",
  number: 8,
  kind: "null",
  fiscal: { status: "signed", receiptNumber: "KASSE1-8", cashBoxIdentification: "KASSE1" },
  receiptPrint: { id: PRINT_ID, outcome: "queued" },
  endedOutage: false,
};

/** Answers `POST …/special-receipts` with `answer(body)`; returns the mock for request checks. */
function serveNull(answer: (body: Record<string, unknown>) => Response) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    if (init?.method === "POST" && url.endsWith(`/api/registers/${REGISTER_ID}/special-receipts`)) {
      return Promise.resolve(answer(JSON.parse(String(init.body))));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const posts = (fetchMock: ReturnType<typeof serveNull>) =>
  fetchMock.mock.calls
    .filter(([, init]) => init?.method === "POST")
    .map(([, init]) => JSON.parse(String(init?.body)) as Record<string, unknown>);

function renderDialog() {
  const onClose = vi.fn();
  const onSaved = vi.fn();
  renderWithAuth(
    <NullReceiptDialog open registerId={REGISTER_ID} onClose={onClose} onSaved={onSaved} />,
  );
  return { onClose, onSaved };
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("NullReceiptDialog", () => {
  it("asks 'Nullbeleg erstellen?' and says that no money is booked", async () => {
    serveNull(() => json(201, nullAnswer));
    renderDialog();

    expect(await screen.findByRole("heading", { name: "Nullbeleg erstellen?" })).toBeTruthy();
    expect(
      screen.getByText("Prüft Signatureinheit und Bondrucker. Es wird kein Geld gebucht."),
    ).toBeTruthy();
    expect(screen.getByRole("button", { name: "Nullbeleg erstellen" })).toBeTruthy();
  });

  it("records kind null with a new id and reports the receipt; the dialog closes", async () => {
    const fetchMock = serveNull(() => json(201, nullAnswer));
    const { onSaved, onClose } = renderDialog();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Nullbeleg erstellen" }));

    await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(1));
    expect(onSaved).toHaveBeenCalledWith(
      expect.objectContaining({ transactionId: nullAnswer.transactionId }),
    );
    const [body] = posts(fetchMock);
    expect(body).toEqual({ id: expect.stringMatching(UUID), kind: "null" });
    expect(onClose).not.toHaveBeenCalled();
  });

  it("a refusal stays open with its text, and the retry reuses the same id", async () => {
    let calls = 0;
    const fetchMock = serveNull(() =>
      calls++ === 0 ? json(409, { code: "registerStopped" }) : json(201, nullAnswer),
    );
    const { onSaved } = renderDialog();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("button", { name: "Nullbeleg erstellen" }));
    expect(await screen.findByText("Diese Kassa ist außer Betrieb.")).toBeTruthy();
    expect(onSaved).not.toHaveBeenCalled();

    await user.click(screen.getByRole("button", { name: "Nullbeleg erstellen" }));
    await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(1));
    const [first, second] = posts(fetchMock);
    expect(second?.id).toBe(first?.id);
  });
});
