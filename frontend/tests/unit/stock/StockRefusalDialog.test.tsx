import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import {
  StockRefusalDialog,
  type StockRefusal,
  type StockRefusalDialogProps,
} from "../../../src/sections/stock/StockRefusalDialog";
import { setViewport } from "../shellTestUtils";

// Contract (ui-routes.md, "Dialogs" → "Stock refusal"; research R6): `insufficientStock` lists what is there and closes
// with "Prüfen"; `stockChanged` lists the figures per line, "Trotzdem abschließen" takes the recalculated lines over and
// finalizes again, "Prüfen" returns to the editor. Both are confirmation dialogs with the title "Bestand hat sich geändert".

const KERZE = "Stumpenkerze rot";
const HAUPT = "Hauptlager";
const LINE_A = "0195f6a0-0000-7000-8000-0000000000a1";
const LOCATION = "0195f6a0-0000-7000-8000-0000000000b1";

const names = {
  articleName: () => KERZE,
  locationName: () => HAUPT,
  recalculated: () => 1.5,
};

function renderDialog(
  refusal: StockRefusal | null,
  overrides: Partial<StockRefusalDialogProps> = {},
) {
  const onCheck = vi.fn();
  const onRecalculate = vi.fn(async () => {});
  const props: StockRefusalDialogProps = {
    refusal,
    ...names,
    onCheck,
    onRecalculate,
    ...overrides,
  };
  const view = render(<StockRefusalDialog {...props} />);
  return { ...view, onCheck, onRecalculate };
}

describe("StockRefusalDialog", () => {
  beforeEach(() => setViewport(false));

  it("renders nothing while there is no refusal", () => {
    renderDialog(null);

    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("lists insufficient stock per line with what is there and closes with Prüfen", async () => {
    const { onCheck, onRecalculate } = renderDialog({
      code: "insufficientStock",
      lines: [{ lineId: LINE_A, locationId: LOCATION, available: 2.5 }],
    });

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.refusal.title") });
    expect(
      within(dialog).getByText(
        t("stock.refusal.insufficient", { article: KERZE, location: HAUPT, available: "2,5" }),
      ),
    ).toBeTruthy();

    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.refusal.check") }));

    expect(onCheck).toHaveBeenCalledTimes(1);
    expect(onRecalculate).not.toHaveBeenCalled();
  });

  it("Prüfen of an insufficient stock refusal is a neutral outline button, not danger", async () => {
    renderDialog({
      code: "insufficientStock",
      lines: [{ lineId: LINE_A, locationId: LOCATION, available: 2.5 }],
    });

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.refusal.title") });
    const check = within(dialog).getByRole("button", { name: t("stock.refusal.check") });
    expect(check.className).not.toMatch(/danger/);
    expect(check.className).not.toMatch(/accent|success/);
  });

  it("shows base stock, current stock and the recalculated change for a changed stock", async () => {
    const { onCheck, onRecalculate } = renderDialog({
      code: "stockChanged",
      lines: [{ lineId: LINE_A, locationId: LOCATION, baseStock: 4, currentStock: 6 }],
    });

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.refusal.title") });
    expect(
      within(dialog).getByText(
        t("stock.refusal.changed", {
          article: KERZE,
          location: HAUPT,
          base: "4",
          current: "6",
          change: "+1,5",
        }),
      ),
    ).toBeTruthy();

    await userEvent.click(
      within(dialog).getByRole("button", { name: t("stock.refusal.recalculate") }),
    );
    expect(onRecalculate).toHaveBeenCalledTimes(1);
    expect(onCheck).not.toHaveBeenCalled();
  });

  it("returns to the editor with Prüfen for a changed stock", async () => {
    const { onCheck, onRecalculate } = renderDialog({
      code: "stockChanged",
      lines: [{ lineId: LINE_A, locationId: LOCATION, baseStock: 4, currentStock: 6 }],
    });

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.refusal.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.refusal.check") }));

    expect(onCheck).toHaveBeenCalledTimes(1);
    expect(onRecalculate).not.toHaveBeenCalled();
  });

  it("has no axe violations for either variant", async () => {
    const insufficient = renderDialog({
      code: "insufficientStock",
      lines: [{ lineId: LINE_A, locationId: LOCATION, available: 0 }],
    });
    await screen.findByRole("alertdialog", { name: t("stock.refusal.title") });
    expect((await axe(document.body)).violations).toEqual([]);
    insufficient.unmount();

    renderDialog({
      code: "stockChanged",
      lines: [{ lineId: LINE_A, locationId: LOCATION, baseStock: 4, currentStock: 6 }],
    });
    await screen.findByRole("alertdialog", { name: t("stock.refusal.title") });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
