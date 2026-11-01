import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { LookupPreviewDialog } from "../../../src/sections/stock/LookupPreviewDialog";
import type { LookupArticle } from "../../../src/sections/stock/types";
import { setViewport } from "../shellTestUtils";
import { CANDLE, PAPER } from "./lookupFixtures";

// Contract (ui-routes.md, "Dialogs" → "Lookup preview"): title "Treffer für „{input}“", table Hersteller-Nr., Name,
// Kategorie, EANs, Bestand (delivery: total; transfer and correction: at the location); deactivated rows
// carry the badge "Deaktiviert"; arrow keys move the selection, Enter or a click adds and closes; above 20
// matches "{n} Treffer, die ersten 20 werden angezeigt. Bitte die Suche genauer fassen."; the two create buttons ("Neuer Artikel mit Name „{input}“" and
// "Neuer Artikel mit Herstellerartikelnummer „{input}“") only for deliveries, next to "Abbrechen".

beforeEach(() => setViewport(false));

function renderPreview(
  overrides: Partial<{
    input: string;
    matches: LookupArticle[];
    matchCount: number;
    stockOf: "total" | "location";
    onCreate: ((prefill: { name: string } | { manufacturerNumber: string }) => void) | undefined;
  }> = {},
) {
  const props = {
    open: true,
    input: "Kerze",
    matches: [CANDLE, PAPER],
    matchCount: 2,
    stockOf: "total" as const,
    onSelect: vi.fn(),
    onCreate: vi.fn(),
    onCancel: vi.fn(),
    ...overrides,
  };
  const view = render(<LookupPreviewDialog {...props} />);
  return { ...view, props };
}

describe("LookupPreviewDialog", () => {
  it("shows the matches in a table with the columns of the contract", () => {
    renderPreview();

    const dialog = screen.getByRole("dialog", {
      name: t("stock.preview.title", { input: "Kerze" }),
    });
    const table = within(dialog).getByRole("grid");
    const headers = within(table)
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers).toEqual([
      t("stock.preview.column.manufacturerNumber"),
      t("stock.preview.column.name"),
      t("stock.preview.column.category"),
      t("stock.preview.column.eans"),
      t("stock.preview.column.stock"),
    ]);
    const first = within(table).getAllByRole("row")[1]!;
    expect(first.querySelectorAll("td")[0]?.textContent).toBe("HK-1043");
    expect(first.textContent ?? "").toContain("Stumpenkerze rot");
    expect(first.textContent ?? "").toContain("Weihnachten | Kerzen");
    expect(first.textContent ?? "").toContain("4 006381 333931");
    expect(first.querySelectorAll("td")[4]?.textContent).toBe("2,5");
  });

  it("shows a dash for an article without manufacturer number", () => {
    renderPreview();

    const second = screen.getAllByRole("row")[2]!;
    expect(second.querySelectorAll("td")[0]?.textContent).toBe("—");
  });

  it("shows no number next to the article names", () => {
    renderPreview();

    expect(screen.queryByText("1043")).toBeNull();
    expect(screen.queryByText("Nr.")).toBeNull();
  });

  it("shows the stock at the chosen location when asked to", () => {
    renderPreview({ stockOf: "location" });

    const stock = screen.getAllByRole("row")[1]!.querySelectorAll("td")[4];
    expect(stock?.textContent).toBe("1");
  });

  it("marks deactivated articles", () => {
    renderPreview();

    const deactivated = screen.getByRole("row", { name: /Kerzenstummel weiß/ });
    expect(within(deactivated).getByText(t("stock.badge.inactive"))).toBeTruthy();
  });

  it("a deactivated article can be chosen like any other (the editor asks to reactivate it)", async () => {
    const { props } = renderPreview();

    await userEvent.click(screen.getByRole("row", { name: /Kerzenstummel weiß/ }));

    expect(props.onSelect).toHaveBeenCalledWith(PAPER);
  });

  it("arrow keys move the selection and Enter adds the selected article", async () => {
    const { props } = renderPreview();
    const rows = screen.getAllByRole("row").slice(1);
    rows[0]!.focus();

    await userEvent.keyboard("{ArrowDown}{Enter}");

    expect(props.onSelect).toHaveBeenCalledWith(PAPER);
  });

  it("a click adds the article", async () => {
    const { props } = renderPreview();

    await userEvent.click(screen.getByRole("row", { name: /Stumpenkerze rot/ }));

    expect(props.onSelect).toHaveBeenCalledWith(CANDLE);
  });

  it("offers the two create buttons for deliveries, with the input as name or manufacturer number", async () => {
    const { props } = renderPreview({ input: "Kerze" });

    await userEvent.click(screen.getByRole("button", { name: "Neuer Artikel mit Name „Kerze“" }));
    expect(props.onCreate).toHaveBeenLastCalledWith({ name: "Kerze" });

    await userEvent.click(
      screen.getByRole("button", { name: "Neuer Artikel mit Herstellerartikelnummer „Kerze“" }),
    );
    expect(props.onCreate).toHaveBeenLastCalledWith({ manufacturerNumber: "Kerze" });
    expect(props.onSelect).not.toHaveBeenCalled();
  });

  it("does not offer a new article without a create option", () => {
    renderPreview({ onCreate: undefined });

    expect(screen.queryByRole("button", { name: /^Neuer Artikel mit/ })).toBeNull();
  });

  it("says so when there are more matches than shown", () => {
    renderPreview({ matchCount: 51 });

    expect(screen.getByText(t("stock.preview.more", { count: 51 }))).toBeTruthy();
    expect(screen.getByText(/^51 Treffer, die ersten 20 werden angezeigt\./)).toBeTruthy();
  });

  it("Cancel closes without adding", async () => {
    const { props } = renderPreview();

    await userEvent.click(screen.getByRole("button", { name: t("common.cancel") }));

    expect(props.onCancel).toHaveBeenCalled();
    expect(props.onSelect).not.toHaveBeenCalled();
  });

  it("has no accessibility violations", async () => {
    renderPreview();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
