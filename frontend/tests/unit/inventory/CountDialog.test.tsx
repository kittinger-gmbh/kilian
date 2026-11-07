// Red until T044: frontend/src/sections/inventory/CountDialog.tsx does not exist yet.
// Contract (specs/006-inventur/contracts/ui-routes.md "Count dialog", research R6, R9; T039).
//
// API the implementer provides (named export `CountDialog`, frontend/src/sections/inventory/CountDialog.tsx):
//   CountDialogProps {
//     article: InventoryArticle;   // sections/inventory/types.ts
//     initial?: { quantity: number; valuation: number; isValuationAdjusted: boolean };
//                                  // edit of an entry; absent = new count
//     canRemember: boolean;        // articles.edit; unticked and disabled "Bewertung merken" when false
//     onSave(input: { quantity: number; valuation: number; rememberValuation: boolean }): Promise<CountSaveResult>;
//     onSaved(message: string): void;  // the composed success text; the parent closes the dialog
//     onCancel(): void;            // Escape and "Abbrechen"
//   }
//   type CountSaveResult =
//     | { kind: "saved"; revaluedCount: number }
//     | { kind: "articleChanged"; article: InventoryArticle }  // 412: show the message, valuation = article.defaultValuation
//     | { kind: "failed" };                                    // the dialog stays open
// The parent mounts the dialog only while it is open (it calls showModal on mount). The decimal confirmation uses
// useDecimalConfirm's ConfirmDialog ("Kommazahl bestätigen", stock.decimal.* texts).

import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { CountDialog } from "../../../src/sections/inventory/CountDialog";
import type { InventoryArticle } from "../../../src/sections/inventory/types";
import { playError, playSuccess } from "../../../src/sections/inventory/feedbackTones";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import { setViewport } from "../shellTestUtils";

vi.mock("../../../src/sections/inventory/feedbackTones", () => ({
  playSuccess: vi.fn(),
  playError: vi.fn(),
}));

const ARTICLE_NAME = "Stumpenkerze rot";

const article: InventoryArticle = {
  id: "0195f6a0-0000-7000-8000-000000000001",
  name: ARTICLE_NAME,
  manufacturerNumber: "HK-1042",
  vendor: { id: "00000000-0000-0000-0000-0000000000a1", name: "Dekowelt", calculationFactor: 2.5 },
  categoryDisplayName: "Weihnachten | Kerzen",
  buyingPrice: 3.98,
  sellingPrice: 10,
  valuation: null,
  defaultValuation: 3.98,
  valueBasis: "buyingPrice",
  isActive: true,
  etag: '"a1"',
};

const saved = (revaluedCount = 0) => ({ kind: "saved" as const, revaluedCount });

type SaveInput = { quantity: number; valuation: number; rememberValuation: boolean };
type SaveResult =
  | { kind: "saved"; revaluedCount: number }
  | { kind: "articleChanged"; article: InventoryArticle }
  | { kind: "failed" };

let onSave: Mock<(input: SaveInput) => Promise<SaveResult>>;
let onSaved: Mock<(message: string) => void>;
let onCancel: Mock<() => void>;

function renderDialog(
  props: Partial<{
    article: InventoryArticle;
    initial: { quantity: number; valuation: number; isValuationAdjusted: boolean };
    canRemember: boolean;
  }> = {},
) {
  return render(
    <CountDialog
      article={props.article ?? article}
      initial={props.initial}
      canRemember={props.canRemember ?? true}
      onSave={onSave}
      onSaved={onSaved}
      onCancel={onCancel}
    />,
  );
}

const quantityField = () => screen.getByRole<HTMLInputElement>("textbox", { name: "Anzahl" });
const valuationField = () => screen.getByRole<HTMLInputElement>("textbox", { name: "Bewertung" });
const rememberBox = () =>
  screen.getByRole<HTMLInputElement>("checkbox", { name: "Bewertung merken" });
const saveButton = () => screen.getByRole("button", { name: "Speichern" });
const cancelButton = () => screen.getByRole("button", { name: "Abbrechen" });

/** The text of the compact data list entry with this label ("Kalkulation" → "2,50"). */
function dataOf(label: string): string {
  return screen.getByText(label, { selector: "dt" }).nextElementSibling?.textContent ?? "";
}

/** The visible text of everything the field points to with aria-describedby. */
function description(field: HTMLElement): string {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

beforeEach(() => {
  setViewport(false);
  onSave = vi.fn<(input: SaveInput) => Promise<SaveResult>>().mockResolvedValue(saved());
  onSaved = vi.fn<(message: string) => void>();
  onCancel = vi.fn<() => void>();
});

afterEach(() => {
  vi.clearAllMocks();
});

describe("Count dialog", () => {
  it("shows the article as title and the compact data including the Kalkulation", () => {
    renderDialog();
    expect(screen.getByRole("heading", { level: 2, name: ARTICLE_NAME })).toBeTruthy();
    expect(dataOf("Lieferant")).toBe("Dekowelt");
    expect(dataOf("Herstellerartikelnummer")).toBe("HK-1042");
    expect(dataOf("Kategorie")).toBe("Weihnachten | Kerzen");
    expect(dataOf("EK netto")).toBe(formatEuro(3.98));
    expect(dataOf("VK brutto")).toBe(formatEuro(10));
    expect(dataOf("Kalkulation")).toBe("2,50");
  });

  it("focuses an empty Anzahl for a new count", () => {
    renderDialog();
    expect(quantityField()).toBe(document.activeElement);
    expect(quantityField()).toHaveProperty("value", "");
  });

  it("prefills and selects the Anzahl of an entry being edited", () => {
    renderDialog({ initial: { quantity: 2, valuation: 3.98, isValuationAdjusted: false } });
    expect(quantityField()).toHaveProperty("value", "2");
    expect(quantityField()).toBe(document.activeElement);
    expect(quantityField().selectionStart).toBe(0);
    expect(quantityField().selectionEnd).toBe(1);
  });

  it("prefills the Bewertung with the EK netto basis and says where it comes from", () => {
    renderDialog();
    expect(valuationField()).toHaveProperty("value", "3,98");
    expect(description(valuationField())).toContain("Aus EK netto");
  });

  it("prefills the Bewertung with the stored valuation basis", () => {
    renderDialog({
      article: { ...article, valuation: 4.5, defaultValuation: 4.5, valueBasis: "valuation" },
    });
    expect(valuationField()).toHaveProperty("value", "4,50");
    expect(description(valuationField())).toContain("Aus der gespeicherten Bewertung");
  });

  it("says that an adjusted entry was adjusted for this entry", () => {
    renderDialog({
      initial: { quantity: 2, valuation: 2.5, isValuationAdjusted: true },
    });
    expect(valuationField()).toHaveProperty("value", "2,50");
    expect(description(valuationField())).toContain("Für diesen Eintrag angepasst");
  });

  it("leaves Bewertung merken unticked, with its hint", () => {
    renderDialog();
    expect(rememberBox()).toHaveProperty("checked", false);
    expect(rememberBox()).toHaveProperty("disabled", false);
    expect(description(rememberBox())).toContain(
      "Speichert die Bewertung am Artikel und übernimmt sie in offene Inventuren.",
    );
  });

  it("disables Bewertung merken without articles.edit", () => {
    renderDialog({ canRemember: false });
    expect(rememberBox()).toHaveProperty("disabled", true);
    expect(rememberBox()).toHaveProperty("checked", false);
  });

  it("saves with Enter in the Anzahl field", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "3{Enter}");
    await waitFor(() =>
      expect(onSave).toHaveBeenCalledWith({
        quantity: 3,
        valuation: 3.98,
        rememberValuation: false,
      }),
    );
    expect(onSaved).toHaveBeenCalledWith("„Stumpenkerze rot“: 3 erfasst.");
  });

  it("saves with Enter in the Bewertung field", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "1");
    await user.clear(valuationField());
    await user.type(valuationField(), "4,10{Enter}");
    await waitFor(() =>
      expect(onSave).toHaveBeenCalledWith({
        quantity: 1,
        valuation: 4.1,
        rememberValuation: false,
      }),
    );
  });

  it("cancels with Escape and with Abbrechen, without saving", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "2");
    await user.keyboard("{Escape}");
    expect(onCancel).toHaveBeenCalledTimes(1);
    await user.click(cancelButton());
    expect(onCancel).toHaveBeenCalledTimes(2);
    expect(onSave).not.toHaveBeenCalled();
  });

  it("refuses a Anzahl of 0 at the field, with the error tone, and sends nothing", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "0");
    await user.click(saveButton());
    expect(await screen.findByText("Bitte eine Anzahl größer als 0 eingeben.")).toBeTruthy();
    expect(quantityField().getAttribute("aria-invalid")).toBe("true");
    expect(onSave).not.toHaveBeenCalled();
    expect(playError).toHaveBeenCalled();
  });

  it("refuses a Bewertung out of range at the field, with the error tone", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "1");
    await user.clear(valuationField());
    await user.type(valuationField(), "100000");
    await user.click(saveButton());
    expect(
      await screen.findByText("Bitte eine Bewertung von 0,00 bis 99.999,99 € eingeben."),
    ).toBeTruthy();
    expect(valuationField().getAttribute("aria-invalid")).toBe("true");
    expect(onSave).not.toHaveBeenCalled();
    expect(playError).toHaveBeenCalled();
  });

  it("asks the decimal confirmation for a decimal Anzahl; Korrigieren returns without saving", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "2,5{Enter}");
    const confirm = await screen.findByRole("alertdialog", { name: "Kommazahl bestätigen" });
    expect(confirm.textContent).toContain(
      "Soll für „Stumpenkerze rot“ die Menge 2,5 übernommen werden?",
    );
    await user.click(screen.getByRole("button", { name: "Korrigieren" }));
    expect(onSave).not.toHaveBeenCalled();
    expect(quantityField()).toBe(document.activeElement);
  });

  it("saves the decimal Anzahl after Übernehmen", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(quantityField(), "2,5{Enter}");
    await user.click(await screen.findByRole("button", { name: "Übernehmen" }));
    await waitFor(() =>
      expect(onSave).toHaveBeenCalledWith({
        quantity: 2.5,
        valuation: 3.98,
        rememberValuation: false,
      }),
    );
  });

  it("reports the success with the revaluation part when the valuation was remembered", async () => {
    const user = userEvent.setup();
    onSave.mockResolvedValue(saved(2));
    renderDialog();
    await user.type(quantityField(), "3");
    await user.click(rememberBox());
    await user.click(saveButton());
    await waitFor(() =>
      expect(onSaved).toHaveBeenCalledWith(
        "„Stumpenkerze rot“: 3 erfasst. Bewertung gespeichert, 2 weitere Einträge angepasst.",
      ),
    );
    expect(onSave).toHaveBeenCalledWith(expect.objectContaining({ rememberValuation: true }));
    expect(playSuccess).toHaveBeenCalled();
  });

  it("reports the success without the second part when no other entry was adjusted", async () => {
    const user = userEvent.setup();
    onSave.mockResolvedValue(saved(0));
    renderDialog();
    await user.type(quantityField(), "3");
    await user.click(rememberBox());
    await user.click(saveButton());
    await waitFor(() =>
      expect(onSaved).toHaveBeenCalledWith("„Stumpenkerze rot“: 3 erfasst. Bewertung gespeichert."),
    );
  });

  it("shows the 412 message and the refreshed valuation when the article changed", async () => {
    const user = userEvent.setup();
    onSave.mockResolvedValue({
      kind: "articleChanged",
      article: {
        ...article,
        valuation: 5.5,
        defaultValuation: 5.5,
        valueBasis: "valuation",
        etag: '"a2"',
      },
    });
    renderDialog();
    await user.type(quantityField(), "1");
    await user.click(rememberBox());
    await user.click(saveButton());
    const alert = await screen.findByText(
      "Der Artikel wurde inzwischen geändert. Die aktuelle Bewertung wird angezeigt.",
    );
    expect(alert.getAttribute("role")).toBe("alert");
    expect(valuationField()).toHaveProperty("value", "5,50");
    expect(onSaved).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    const { container } = renderDialog();
    expect((await axe(container)).violations).toEqual([]);
  });
});
