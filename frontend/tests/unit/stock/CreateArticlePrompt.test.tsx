import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { CreateArticlePrompt } from "../../../src/sections/stock/CreateArticlePrompt";
import { setViewport } from "../shellTestUtils";

// Contract (ui-routes.md, "Dialogs" → "Create prompt"): "Kein Artikel gefunden" / "Für „{input}“ gibt es bei
// {vendor} keinen Artikel. Möchten Sie einen neuen Artikel anlegen?" / "Neuen Artikel anlegen" (filled rust) /
// "Abbrechen" (keeps the input).

beforeEach(() => setViewport(false));

function renderPrompt() {
  const props = {
    open: true,
    input: "4006381333931",
    vendorName: "Dekowelt",
    onCreate: vi.fn(),
    onCancel: vi.fn(),
  };
  render(<CreateArticlePrompt {...props} />);
  return props;
}

describe("CreateArticlePrompt", () => {
  it("names the input and the vendor", () => {
    renderPrompt();

    const dialog = screen.getByRole("alertdialog", { name: t("stock.create.title") });
    expect(dialog.textContent ?? "").toContain(
      t("stock.create.body", { input: "4006381333931", vendor: "Dekowelt" }),
    );
  });

  it("the confirm button hands over to the article form", async () => {
    const props = renderPrompt();

    await userEvent.click(screen.getByRole("button", { name: t("stock.create.confirm") }));

    expect(props.onCreate).toHaveBeenCalledTimes(1);
  });

  it("Cancel keeps the input and creates nothing", async () => {
    const props = renderPrompt();

    await userEvent.click(screen.getByRole("button", { name: t("common.cancel") }));

    expect(props.onCancel).toHaveBeenCalled();
    expect(props.onCreate).not.toHaveBeenCalled();
  });

  it("has no accessibility violations", async () => {
    renderPrompt();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
