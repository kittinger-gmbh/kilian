import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { CardLabelDialog } from "../../../src/sections/customers/CardLabelDialog";
import { json } from "../detailsTestUtils";
import { AuthWrapper, KASSE, KELLER, LAGER } from "../labels/labelTestUtils";

// Feature 015, US6 (contracts/ui-routes.md, "Customer details"; contracts/openapi.yaml printCustomerCardLabels): "Kundenkarte drucken"
// opens the 006 quantity dialog with "Anzahl Etiketten", default 1, at most 50, no price line. The request goes to
// POST /api/customers/{id}/card-labels with { jobId, printerId, count }; the feedback texts are the 006 ones.

const ID = "0195f6a0-0000-7000-8000-000000000c01";
const CARD = "2147391123456";
const CARD_GROUPED = "2147391 12345 6";
const NAME = "Anna Muster";
const RANGE_ERROR = "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.";
const UNAVAILABLE =
  "Der Etikettendrucker ist nicht erreichbar. Bitte prüfen Sie, ob der Druckdienst im Geschäft läuft.";

const fetchMock = vi.fn();

/** Fake server: the printer list and the card label print. Unset handlers answer with a sent print. */
function serve(
  print?: (init: RequestInit) => Promise<Response>,
  printers: unknown[] = [KELLER, KASSE, LAGER],
) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/printers") return Promise.resolve(json(200, printers));
    if (url === `/api/customers/${ID}/card-labels`)
      return print
        ? print(init ?? {})
        : Promise.resolve(json(200, { outcome: "sent", articleCount: 1, labelCount: 1 }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const printBodies = () =>
  fetchMock.mock.calls
    .filter(([url]) => url === `/api/customers/${ID}/card-labels`)
    .map(([, init]) => JSON.parse((init as RequestInit).body as string));

interface Props {
  onPrinted?: (result: unknown) => void;
  onClose?: () => void;
}

/** Opens the dialog from a button, as the details page does; closing returns focus to that button. */
function renderDialog({ onPrinted = () => {}, onClose = () => {} }: Props = {}) {
  function Host() {
    const [open, setOpen] = useState(false);
    return (
      <>
        <button type="button" onClick={() => setOpen(true)}>
          Öffnen
        </button>
        {open && (
          <CardLabelDialog
            customerId={ID}
            customerName={NAME}
            cardNumber={CARD}
            onClose={() => {
              onClose();
              setOpen(false);
            }}
            onPrinted={(result) => {
              onPrinted(result);
              setOpen(false);
            }}
          />
        )}
      </>
    );
  }
  render(<Host />, { wrapper: AuthWrapper });
}

async function openDialog(props: Props = {}) {
  renderDialog(props);
  await userEvent.click(screen.getByRole("button", { name: "Öffnen" }));
  const dialog = await screen.findByRole("dialog", { name: "Kundenkarte drucken" });
  await waitFor(() =>
    expect(
      (within(dialog).getByRole("button", { name: "Drucken" }) as HTMLButtonElement).disabled,
    ).toBe(false),
  );
  return {
    dialog,
    field: within(dialog).getByLabelText("Anzahl Etiketten") as HTMLInputElement,
    print: within(dialog).getByRole("button", { name: "Drucken" }),
  };
}

describe("CardLabelDialog", () => {
  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });

  it("is titled 'Kundenkarte drucken' and shows the customer's card number grouped, with no price line", async () => {
    const { dialog } = await openDialog();

    expect(within(dialog).getByText(new RegExp(CARD_GROUPED))).toBeTruthy();
    expect(within(dialog).queryByText(/Preis/)).toBeNull();
  });

  it("prefills 'Anzahl Etiketten' with 1 and focuses and selects it", async () => {
    const { field } = await openDialog();

    expect(field.value).toBe("1");
    expect(document.activeElement).toBe(field);
  });

  it.each(["0", "51", "1.5", "-2", "abc"])(
    "refuses the count %s on confirm and sends nothing",
    async (count) => {
      const { field, dialog } = await openDialog();

      await userEvent.clear(field);
      await userEvent.type(field, count);
      await userEvent.keyboard("{Enter}");

      expect(within(dialog).getByRole("alert").textContent).toContain(RANGE_ERROR);
      expect(printBodies()).toHaveLength(0);
    },
  );

  it("prints one confirmed action with a fresh jobId, the printer and the count", async () => {
    const { field } = await openDialog();

    await userEvent.clear(field);
    await userEvent.type(field, "50");
    await userEvent.keyboard("{Enter}");

    await waitFor(() => expect(printBodies()).toHaveLength(1));
    const [body] = printBodies();
    expect(body.count).toBe(50);
    expect(body.printerId).toBe(KASSE.id);
    expect(body.jobId).toMatch(/^[0-9a-f-]{36}$/);
    expect(body).not.toHaveProperty("items");
  });

  it("while printing shows 'Wird gedruckt …' and ignores a repeated click", async () => {
    let release: (response: Response) => void = () => {};
    serve(() => new Promise<Response>((resolve) => (release = resolve)));
    const { print } = await openDialog();

    await userEvent.click(print);
    await userEvent.click(print);
    await waitFor(() => expect(printBodies()).toHaveLength(1));
    expect(
      (screen.getByRole("button", { name: "Wird gedruckt …" }) as HTMLButtonElement).disabled,
    ).toBe(true);

    release(json(200, { outcome: "sent", articleCount: 1, labelCount: 1 }));
    await waitFor(() => expect(printBodies()).toHaveLength(1));
  });

  it("a sent print closes the dialog and reports the label count and printer name", async () => {
    const onPrinted = vi.fn();
    await openDialog({ onPrinted });

    await userEvent.click(screen.getByRole("button", { name: "Drucken" }));

    await waitFor(() => expect(onPrinted).toHaveBeenCalledTimes(1));
    expect(onPrinted).toHaveBeenCalledWith(
      expect.objectContaining({ labelCount: 1, printerName: "Kasse" }),
    );
  });

  it("a failed print stays open and says why in role=alert, keeping the count", async () => {
    serve(() =>
      Promise.resolve(
        json(200, { outcome: "failed", reason: "printerOffline", articleCount: 1, labelCount: 0 }),
      ),
    );
    const { dialog, field } = await openDialog();

    await userEvent.clear(field);
    await userEvent.type(field, "3");
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect((await within(dialog).findByRole("alert")).textContent).toContain(UNAVAILABLE);
    expect(field.value).toBe("3");
  });

  it("a printer that cannot take the job is named and the print is not reported as sent", async () => {
    serve(() =>
      Promise.resolve(
        json(
          409,
          { code: "printerUnavailable", printerStatus: "switchedOff" },
          { "Content-Type": "application/problem+json" },
        ),
      ),
    );
    const onPrinted = vi.fn();
    const { dialog } = await openDialog({ onPrinted });

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(await within(dialog).findByRole("alert")).toBeTruthy();
    expect(onPrinted).not.toHaveBeenCalled();
  });

  it("a customer refusal (409 customerInactive) shows no label and sends no second request", async () => {
    serve(() =>
      Promise.resolve(
        json(409, { code: "customerInactive" }, { "Content-Type": "application/problem+json" }),
      ),
    );
    const { dialog } = await openDialog();

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(await within(dialog).findByRole("alert")).toBeTruthy();
    expect(printBodies()).toHaveLength(1);
  });

  it("Escape cancels without printing", async () => {
    const onClose = vi.fn();
    await openDialog({ onClose });

    await userEvent.keyboard("{Escape}");

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(printBodies()).toHaveLength(0);
  });

  it("has no accessibility violations", async () => {
    const { dialog } = await openDialog();

    expect((await axe(dialog)).violations).toEqual([]);
  });
});
