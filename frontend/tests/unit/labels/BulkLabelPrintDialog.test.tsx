import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { BulkLabelPrintDialog } from "../../../src/sections/labels/BulkLabelPrintDialog";
import { json } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { CANDLE, CANDLE_EAN, PAPER } from "../stock/lookupFixtures";
import { AuthWrapper } from "./labelTestUtils";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Finalized delivery (MovementDetailsPage)", "Bulk dialog"; spec.md
// FR-021a and Story 3 acceptance scenario 11; design guidelines 4, 5, 8):
//   - native <dialog> "Alle Etiketten drucken", wide variant; table with the columns "Artikel", "Liefermenge", "Etiketten" in
//     line order;
//   - each line with a main EAN has a field "Etiketten für „{name}“" (text, numeric), prefilled with the line total rounded up;
//     a rounded value carries the muted marker "gerundet" linked by aria-describedby; a line without a main EAN shows
//     "Keine EAN – wird übersprungen" and no field;
//   - below the table "Insgesamt {labels} Etiketten für {articles} Artikel." (role="status", live), counting the lines with
//     a count above 0;
//   - each field: whole number 0-50, else "Bitte geben Sie eine ganze Zahl von 0 bis 50 ein." at the field, focus on the first
//     invalid field; all 0 gives "Bitte geben Sie mindestens ein Etikett an.";
//   - "Drucken" sends one job: lines with 0 are left out, the request keeps line order; "Abbrechen" closes; busy and repeat
//     rules as in the quantity dialog; a failed job keeps all counts and the dialog stays open;
//   - success: the dialog reports {labelCount, articleCount} through onPrinted; the German sentence
//     "{labels} Etiketten für {articles} Artikel gedruckt." is the page's confirmation;
//   - card rows below 768 px with data-label on each cell.
//
// Props used here (the contract does not name them; T066 implements these):
//   lines: { id, articleId, articleName, quantity (number | "2,5"-style text), mainEan (string | null) }[]
//   onClose(), onPrinted({ labelCount, articleCount })

const A = CANDLE.id; // "Stumpenkerze rot", EAN 4006381333931
const B = "0195f6a0-0000-7000-8000-0000000000a5"; // "Wachsplatte", decimal total
const C = PAPER.id; // "Kerzenstummel weiß", no EAN: skipped
const D = "0195f6a0-0000-7000-8000-0000000000a6"; // "Lichterkette"
const E = "0195f6a0-0000-7000-8000-0000000000a7"; // "Tannengirlande"

const LINES = [
  { id: "l1", articleId: A, articleName: "Stumpenkerze rot", quantity: 24, mainEan: CANDLE_EAN },
  { id: "l2", articleId: B, articleName: "Wachsplatte", quantity: "2,5", mainEan: "4006381333948" },
  { id: "l3", articleId: C, articleName: "Kerzenstummel weiß", quantity: 4, mainEan: null },
  { id: "l4", articleId: D, articleName: "Lichterkette", quantity: 1, mainEan: "4006381333955" },
  { id: "l5", articleId: E, articleName: "Tannengirlande", quantity: 10, mainEan: "4006381333962" },
];

const TITLE = "Alle Etiketten drucken";
const RANGE_ERROR = "Bitte geben Sie eine ganze Zahl von 0 bis 50 ein.";
const NONE_ERROR = "Bitte geben Sie mindestens ein Etikett an.";
const SKIPPED = "Keine EAN – wird übersprungen";
const FAILED = "Die Etiketten konnten nicht gedruckt werden: Der Drucker meldet einen Fehler.";

const fetchMock = vi.fn();
const printCalls = () => fetchMock.mock.calls.filter(([url]) => url === "/api/label-prints");
const printBodies = () =>
  printCalls().map(([, init]) => JSON.parse((init as RequestInit).body as string));

function serve(print?: (init: RequestInit) => Promise<Response>) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/label-prints")
      return print
        ? print(init ?? {})
        : Promise.resolve(json(200, { outcome: "sent", articleCount: 3, labelCount: 35 }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderDialog(lines = LINES) {
  const onClose = vi.fn();
  const onPrinted = vi.fn();
  render(<BulkLabelPrintDialog lines={lines} onClose={onClose} onPrinted={onPrinted} />, {
    wrapper: AuthWrapper,
  });
  const dialog = screen.getByRole("dialog", { name: TITLE });
  const field = (name: string) =>
    within(dialog).getByRole("textbox", { name: `Etiketten für „${name}“` }) as HTMLInputElement;
  return { dialog, field, onClose, onPrinted };
}

beforeEach(() => {
  setViewport(false);
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  serve();
});

describe("BulkLabelPrintDialog (US3, T064)", () => {
  it("shows the table with the columns Artikel, Liefermenge, Etiketten in line order", () => {
    const { dialog } = renderDialog();

    const table = within(dialog).getByRole("table");
    const headers = within(table)
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers).toEqual(["Artikel", "Liefermenge", "Etiketten"]);

    const rows = within(table).getAllByRole("row").slice(1);
    const names = rows.map((row) => row.textContent ?? "");
    const order = [
      "Stumpenkerze rot",
      "Wachsplatte",
      "Kerzenstummel weiß",
      "Lichterkette",
      "Tannengirlande",
    ];
    names.forEach((text, index) => expect(text).toContain(order[index]));
  });

  it("prefills each field with the line total rounded up, and marks a rounded one as gerundet", () => {
    const { dialog, field } = renderDialog();

    expect(field("Stumpenkerze rot").value).toBe("24");
    expect(field("Wachsplatte").value).toBe("3");
    expect(field("Lichterkette").value).toBe("1");
    expect(field("Tannengirlande").value).toBe("10");

    const marker = within(dialog).getByText("gerundet");
    expect(field("Wachsplatte").getAttribute("aria-describedby")).toBe(marker.id);
    expect(marker.id).not.toBe("");
  });

  it("a line without a main EAN shows the skip note and no field", () => {
    const { dialog } = renderDialog();

    expect(within(dialog).getByText(SKIPPED)).toBeTruthy();
    expect(
      within(dialog).queryByRole("textbox", { name: "Etiketten für „Kerzenstummel weiß“" }),
    ).toBeNull();
  });

  it("shows the live total of labels and articles below the table", async () => {
    const { dialog, field } = renderDialog();

    const total = within(dialog).getByRole("status");
    expect(total.textContent).toBe("Insgesamt 38 Etiketten für 4 Artikel.");

    await userEvent.clear(field("Wachsplatte"));
    await userEvent.type(field("Wachsplatte"), "0");

    expect(within(dialog).getByRole("status").textContent).toBe(
      "Insgesamt 35 Etiketten für 3 Artikel.",
    );
  });

  it.each(["51", "-1", "2,5"])(
    "refuses %j at the field and stays open without printing",
    async (value) => {
      const { dialog, field } = renderDialog();

      await userEvent.clear(field("Stumpenkerze rot"));
      await userEvent.type(field("Stumpenkerze rot"), value);
      await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

      expect(within(dialog).getByText(RANGE_ERROR)).toBeTruthy();
      expect(field("Stumpenkerze rot").getAttribute("aria-invalid")).toBe("true");
      expect(field("Stumpenkerze rot").getAttribute("aria-describedby")).toBeTruthy();
      expect(document.activeElement).toBe(field("Stumpenkerze rot"));
      expect(printBodies()).toHaveLength(0);
    },
  );

  it("focuses the first invalid field when a later one is invalid too", async () => {
    const { dialog, field } = renderDialog();

    await userEvent.clear(field("Tannengirlande"));
    await userEvent.type(field("Tannengirlande"), "51");
    await userEvent.clear(field("Lichterkette"));
    await userEvent.type(field("Lichterkette"), "-3");
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(document.activeElement).toBe(field("Lichterkette"));
    expect(field("Tannengirlande").getAttribute("aria-invalid")).toBe("true");
    expect(printBodies()).toHaveLength(0);
  });

  it("all counts 0 gives 'mindestens ein Etikett' at the total and prints nothing", async () => {
    const { dialog, field } = renderDialog();

    for (const name of ["Stumpenkerze rot", "Wachsplatte", "Lichterkette", "Tannengirlande"]) {
      await userEvent.clear(field(name));
      await userEvent.type(field(name), "0");
    }
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(within(dialog).getByText(NONE_ERROR)).toBeTruthy();
    expect(printBodies()).toHaveLength(0);
  });

  it("sends one job without the 0-lines, in line order, with a fresh jobId", async () => {
    const { dialog, field, onPrinted } = renderDialog();

    await userEvent.clear(field("Wachsplatte"));
    await userEvent.type(field("Wachsplatte"), "0");
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(printCalls()).toHaveLength(1);
    const [body] = printBodies();
    expect(body.jobId).toMatch(/^[0-9a-f-]{36}$/i);
    expect(body.items).toEqual([
      { articleId: A, count: 24 },
      { articleId: D, count: 1 },
      { articleId: E, count: 10 },
    ]);
    expect(onPrinted).toHaveBeenCalledWith(
      expect.objectContaining({ labelCount: 35, articleCount: 3 }),
    );
  });

  it("a failed job keeps every count and the dialog stays open with the reason", async () => {
    serve(() =>
      Promise.resolve(
        json(200, { outcome: "failed", reason: "printerError", articleCount: 3, labelCount: 35 }),
      ),
    );
    const { dialog, field, onPrinted } = renderDialog();

    await userEvent.clear(field("Wachsplatte"));
    await userEvent.type(field("Wachsplatte"), "0");
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect((await within(dialog).findByRole("alert")).textContent).toBe(FAILED);
    expect(field("Stumpenkerze rot").value).toBe("24");
    expect(field("Wachsplatte").value).toBe("0");
    expect(field("Lichterkette").value).toBe("1");
    expect(field("Tannengirlande").value).toBe("10");
    expect(screen.getByRole("dialog", { name: TITLE })).toBeTruthy();
    expect(onPrinted).not.toHaveBeenCalled();
  });

  it("while printing 'Drucken' reads 'Wird gedruckt …' and ignores a repeated click or Enter", async () => {
    serve(() => new Promise<Response>(() => {}));
    const { dialog, field } = renderDialog();

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));
    const busy = within(dialog).getByRole("button", { name: "Wird gedruckt …" });
    expect((busy as HTMLButtonElement).disabled).toBe(true);

    field("Lichterkette").focus();
    await userEvent.keyboard("{Enter}");
    await userEvent.click(busy);

    expect(printCalls()).toHaveLength(1);
  });

  it("Abbrechen closes without printing", async () => {
    const { dialog, onClose } = renderDialog();

    await userEvent.click(within(dialog).getByRole("button", { name: "Abbrechen" }));

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(printCalls()).toHaveLength(0);
  });

  it("on a phone the lines are card rows with data-label on each cell", () => {
    setViewport(true);
    renderDialog();

    for (const label of ["Artikel", "Liefermenge", "Etiketten"]) {
      expect(document.querySelectorAll(`[data-label="${label}"]`)).toHaveLength(LINES.length);
    }
  });

  it("has no accessibility violations", async () => {
    const { dialog } = renderDialog();

    expect((await axe(dialog)).violations).toEqual([]);
  });
});
