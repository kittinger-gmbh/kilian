// Red until T111 (frontend/src/sections/pos/CashMovementDialog.tsx) exists: the file is a stub that renders nothing.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Deposit / withdrawal dialog", spec FR-019 to FR-021 of US5
// (feature 010 spec US5: deposits and withdrawals with amount and reason, refusal below zero).
// Props under test (as in the stub): open, registerId, kind, onClose, onSaved.
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CashMovementDialog } from "../../../src/sections/pos/CashMovementDialog";
import { eur, json, renderWithAuth, REGISTER_ID } from "./posTestUtils";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Answers `POST …/cash-movements` with `answer(body)`; returns the mock for request checks. */
function serveCash(answer: (body: Record<string, unknown>) => Response) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    if (init?.method === "POST" && url.endsWith("/cash-movements")) {
      return Promise.resolve(answer(JSON.parse(String(init.body))));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const postedBodies = (fetchMock: ReturnType<typeof serveCash>) =>
  fetchMock.mock.calls
    .filter(([, init]) => init?.method === "POST")
    .map(([, init]) => JSON.parse(String(init?.body)) as Record<string, unknown>);

function renderDialog(kind: "deposit" | "withdrawal") {
  const onClose = vi.fn();
  const onSaved = vi.fn();
  const view = renderWithAuth(
    <CashMovementDialog
      open
      registerId={REGISTER_ID}
      kind={kind}
      onClose={onClose}
      onSaved={onSaved}
    />,
  );
  return { onClose, onSaved, unmount: view.unmount };
}

/** Types an amount on the number pad opened from the amount field, then OK. */
async function typeAmount(user: ReturnType<typeof userEvent.setup>, keys: string[]) {
  await user.click(screen.getByRole("button", { name: /^Betrag/ }));
  for (const key of keys) {
    await user.click(screen.getByRole("button", { name: key }));
  }
  await user.click(screen.getByRole("button", { name: "OK" }));
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("CashMovementDialog", () => {
  it("is titled Einlage for a deposit and Entnahme for a withdrawal", () => {
    const { unmount } = renderDialog("deposit");
    expect(screen.getByRole("alertdialog", { name: "Einlage" })).toBeTruthy();
    unmount();
    renderDialog("withdrawal");
    expect(screen.getByRole("alertdialog", { name: "Entnahme" })).toBeTruthy();
  });

  it("suggests Wechselgeld for a deposit and fills it into the reason", async () => {
    const user = userEvent.setup();
    renderDialog("deposit");
    expect(screen.queryByRole("button", { name: "Bankeinzahlung" })).toBeNull();
    await user.click(screen.getByRole("button", { name: "Wechselgeld" }));
    expect((screen.getByRole("textbox", { name: "Grund" }) as HTMLInputElement).value).toBe(
      "Wechselgeld",
    );
  });

  it("suggests Bankeinzahlung for a withdrawal and fills it into the reason", async () => {
    const user = userEvent.setup();
    renderDialog("withdrawal");
    expect(screen.queryByRole("button", { name: "Wechselgeld" })).toBeNull();
    await user.click(screen.getByRole("button", { name: "Bankeinzahlung" }));
    expect((screen.getByRole("textbox", { name: "Grund" }) as HTMLInputElement).value).toBe(
      "Bankeinzahlung",
    );
  });

  it("refuses to save without a reason and sends nothing", async () => {
    const user = userEvent.setup();
    const fetchMock = serveCash(() => json(201, {}));
    renderDialog("deposit");
    await typeAmount(user, ["1", "0", "0"]);
    await user.click(screen.getByRole("button", { name: "Speichern" }));
    expect(await screen.findByRole("alert")).toBeTruthy();
    expect(postedBodies(fetchMock)).toHaveLength(0);
  });

  it("refuses an amount of 0,00 € and sends nothing", async () => {
    const user = userEvent.setup();
    const fetchMock = serveCash(() => json(201, {}));
    renderDialog("deposit");
    await user.type(screen.getByRole("textbox", { name: "Grund" }), "Wechselgeld");
    await typeAmount(user, ["0"]);
    await user.click(screen.getByRole("button", { name: "Speichern" }));
    expect(await screen.findByRole("alert")).toBeTruthy();
    expect(postedBodies(fetchMock)).toHaveLength(0);
  });

  it("hands the id of a signed deposit to onSaved, so the page can offer 'Beleg drucken' (feature 012)", async () => {
    const user = userEvent.setup();
    serveCash((body) =>
      json(201, {
        id: body.id,
        number: 1,
        kind: "deposit",
        amount: 100,
        balanceAfter: 100,
        reason: "Wechselgeld",
        register: { id: REGISTER_ID, name: "Kasse 1" },
        businessDay: "2026-11-14",
        fiscal: { status: "signed", receiptNumber: "KASSE1-3" },
      }),
    );
    const { onSaved } = renderDialog("deposit");
    await typeAmount(user, ["1", "0", "0"]);
    await user.click(screen.getByRole("button", { name: "Wechselgeld" }));
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(1));
    expect(onSaved).toHaveBeenCalledWith(
      `Einlage 1 über ${eur(100)} gespeichert.`,
      expect.stringMatching(UUID),
    );
  });

  it("saves a deposit with a client id and reports Einlage {Nr} über {Betrag} gespeichert.", async () => {
    const user = userEvent.setup();
    const fetchMock = serveCash((body) =>
      json(201, {
        id: body.id,
        number: 1,
        kind: "deposit",
        amount: 100,
        balanceAfter: 100,
        reason: "Wechselgeld",
        register: { id: REGISTER_ID, name: "Kasse 1" },
        businessDay: "2026-11-14",
      }),
    );
    const { onSaved, onClose } = renderDialog("deposit");
    await typeAmount(user, ["1", "0", "0"]);
    await user.click(screen.getByRole("button", { name: "Wechselgeld" }));
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    await waitFor(() =>
      expect(onSaved).toHaveBeenCalledWith(`Einlage 1 über ${eur(100)} gespeichert.`),
    );
    expect(onClose).toHaveBeenCalled();
    const [body] = postedBodies(fetchMock);
    expect(body).toMatchObject({ kind: "deposit", amount: 100, reason: "Wechselgeld" });
    expect(String(body?.id)).toMatch(UUID);
  });

  it("sends a withdrawal amount as a positive number", async () => {
    const user = userEvent.setup();
    const fetchMock = serveCash((body) =>
      json(201, { id: body.id, number: 2, kind: "withdrawal", amount: -60, balanceAfter: 40 }),
    );
    renderDialog("withdrawal");
    await typeAmount(user, ["6", "0"]);
    await user.click(screen.getByRole("textbox", { name: "Grund" }));
    await user.type(screen.getByRole("textbox", { name: "Grund" }), "Einkauf");
    await user.click(screen.getByRole("button", { name: "Speichern" }));
    await waitFor(() => expect(postedBodies(fetchMock)).toHaveLength(1));
    expect(postedBodies(fetchMock)[0]).toMatchObject({ kind: "withdrawal", amount: 60 });
  });

  it("shows the refusal of a withdrawal above the balance and keeps the dialog open", async () => {
    const user = userEvent.setup();
    const onSaved = vi.fn();
    serveCash(() => json(409, { code: "insufficientCash", available: 40 }));
    renderWithAuth(
      <CashMovementDialog
        open
        registerId={REGISTER_ID}
        kind="withdrawal"
        onClose={vi.fn()}
        onSaved={onSaved}
      />,
    );
    await typeAmount(user, ["1", "5", "0"]);
    await user.click(screen.getByRole("textbox", { name: "Grund" }));
    await user.type(screen.getByRole("textbox", { name: "Grund" }), "Einkauf");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    expect(
      await screen.findByText(`In der Kassa sind nur ${eur(40).replace(/\u00a0/g, " ")}.`),
    ).toBeTruthy();
    expect(screen.getByRole("alertdialog", { name: "Entnahme" })).toBeTruthy();
    expect(onSaved).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    renderDialog("deposit");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
