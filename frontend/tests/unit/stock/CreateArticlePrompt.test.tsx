import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { CreateArticlePrompt } from "../../../src/sections/stock/CreateArticlePrompt";
import { setViewport } from "../shellTestUtils";

// Contract (ui-routes.md, "Dialogs" → "EAN-miss dialog" and "Create prompt"):
//   - text without a hit: "Kein Artikel gefunden" / "Für „{input}“ gibt es bei {vendor} keinen Artikel." / "Neuer Artikel
//     mit Name „{input}“" / "Neuer Artikel mit Herstellerartikelnummer „{input}“" / "Abbrechen" (keeps the input).
//   - valid EAN without article: "Keine Artikel mit der EAN {ean} bei {vendor}." / "Nach Name oder
//     Herstellerartikelnummer suchen" / "Neuen Artikel mit dieser EAN anlegen" / "Abbrechen".

beforeEach(() => setViewport(false));

function renderPrompt(kind: "ean" | "text" = "text", input = "4006381333931") {
  const props = {
    open: true,
    kind,
    input,
    vendorName: "Dekowelt",
    onCreate: vi.fn(),
    onSearch: vi.fn(),
    onCancel: vi.fn(),
  };
  render(<CreateArticlePrompt {...props} />);
  return props;
}

describe("CreateArticlePrompt", () => {
  describe("text without a hit", () => {
    it("names the input and the vendor", () => {
      renderPrompt("text");

      const dialog = screen.getByRole("alertdialog", { name: t("stock.create.title") });
      expect(dialog.textContent ?? "").toContain(
        t("stock.create.body", { input: "4006381333931", vendor: "Dekowelt" }),
      );
    });

    it("offers a new article with the name, and with the manufacturer number", async () => {
      const props = renderPrompt("text", "Kerze");

      await userEvent.click(screen.getByRole("button", { name: "Neuer Artikel mit Name „Kerze“" }));
      expect(props.onCreate).toHaveBeenLastCalledWith({ name: "Kerze" });

      await userEvent.click(
        screen.getByRole("button", { name: "Neuer Artikel mit Herstellerartikelnummer „Kerze“" }),
      );
      expect(props.onCreate).toHaveBeenLastCalledWith({ manufacturerNumber: "Kerze" });
      expect(props.onSearch).not.toHaveBeenCalled();
    });

    it("cuts a long input in the button text only", () => {
      const long = "Stumpenkerze rot mit extra langem Namen und Zusatz für die Anzeige";
      renderPrompt("text", long);

      expect(
        screen.getByRole("button", { name: `Neuer Artikel mit Name „${long.slice(0, 40)}…“` }),
      ).toBeTruthy();
      expect(screen.getByRole("alertdialog").textContent ?? "").toContain(long);
    });

    it("offers no EAN button", () => {
      renderPrompt("text");

      expect(screen.queryByRole("button", { name: t("stock.eanMiss.search") })).toBeNull();
      expect(screen.queryByRole("button", { name: t("stock.eanMiss.create") })).toBeNull();
    });

    it("Cancel keeps the input and creates nothing", async () => {
      const props = renderPrompt("text");

      await userEvent.click(screen.getByRole("button", { name: t("common.cancel") }));

      expect(props.onCancel).toHaveBeenCalled();
      expect(props.onCreate).not.toHaveBeenCalled();
    });
  });

  describe("valid EAN without article", () => {
    it("names the EAN and the vendor", () => {
      renderPrompt("ean");

      const dialog = screen.getByRole("alertdialog", { name: t("stock.create.title") });
      expect(dialog.textContent ?? "").toContain(
        t("stock.eanMiss.body", { ean: "4006381333931", vendor: "Dekowelt" }),
      );
    });

    it("the search button hands over to the text search", async () => {
      const props = renderPrompt("ean");

      await userEvent.click(screen.getByRole("button", { name: t("stock.eanMiss.search") }));

      expect(props.onSearch).toHaveBeenCalledTimes(1);
      expect(props.onCreate).not.toHaveBeenCalled();
    });

    it("the create button creates with the EAN", async () => {
      const props = renderPrompt("ean");

      await userEvent.click(screen.getByRole("button", { name: t("stock.eanMiss.create") }));

      expect(props.onCreate).toHaveBeenCalledWith({ ean: "4006381333931" });
    });

    it("offers no name or manufacturer number buttons", () => {
      renderPrompt("ean");

      expect(screen.queryByRole("button", { name: /^Neuer Artikel mit Name/ })).toBeNull();
    });

    it("Cancel keeps the input and creates nothing", async () => {
      const props = renderPrompt("ean");

      await userEvent.click(screen.getByRole("button", { name: t("common.cancel") }));

      expect(props.onCancel).toHaveBeenCalled();
      expect(props.onCreate).not.toHaveBeenCalled();
      expect(props.onSearch).not.toHaveBeenCalled();
    });
  });

  it("has no accessibility violations", async () => {
    renderPrompt("ean");

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
