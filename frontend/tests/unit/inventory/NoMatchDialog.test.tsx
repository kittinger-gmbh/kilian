// Red until T044: frontend/src/sections/inventory/NoMatchDialog.tsx does not exist yet.
// Contract (specs/007-inventur/contracts/ui-routes.md "No-match dialog"; T039).
//
// API the implementer provides (named export `NoMatchDialog`, frontend/src/sections/inventory/NoMatchDialog.tsx):
//   NoMatchDialogProps {
//     kind: "ean" | "text";        // a valid EAN without article, or any other input
//     input: string;               // the EAN (normalised) or the typed text
//     onAdvancedSearch(): void;    // "Erweiterte Suche" (default button, focused on open; Enter activates it)
//     onCancel(): void;            // "Abbrechen" and Escape
//   }
// The parent mounts the dialog only while it is open (it calls showModal on mount).
// Texts: "Kein Artikel mit der EAN {ean} gefunden." (ean) and "Kein Artikel zu „{input}“ gefunden." (text).

import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { NoMatchDialog } from "../../../src/sections/inventory/NoMatchDialog";
import { setViewport } from "../shellTestUtils";

const EAN = "4006381333931";

let onAdvancedSearch: Mock<() => void>;
let onCancel: Mock<() => void>;

function renderEan() {
  return render(
    <NoMatchDialog
      kind="ean"
      input={EAN}
      onAdvancedSearch={onAdvancedSearch}
      onCancel={onCancel}
    />,
  );
}

function renderText() {
  return render(
    <NoMatchDialog
      kind="text"
      input="Kerzen rot"
      onAdvancedSearch={onAdvancedSearch}
      onCancel={onCancel}
    />,
  );
}

beforeEach(() => {
  setViewport(false);
  onAdvancedSearch = vi.fn<() => void>();
  onCancel = vi.fn<() => void>();
});

afterEach(() => {
  vi.clearAllMocks();
});

describe("No-match dialog", () => {
  it("names the EAN that has no article", () => {
    renderEan();
    expect(screen.getByText(`Kein Artikel mit der EAN ${EAN} gefunden.`)).toBeTruthy();
  });

  it("names the typed text when the input is not an EAN", () => {
    renderText();
    expect(screen.getByText("Kein Artikel zu „Kerzen rot“ gefunden.")).toBeTruthy();
    expect(screen.queryByText(/mit der EAN/)).not.toBeTruthy();
  });

  it("focuses Erweiterte Suche on open, with Abbrechen beside it", () => {
    renderEan();
    expect(screen.getByRole("button", { name: "Erweiterte Suche" })).toBe(document.activeElement);
    expect(screen.getByRole("button", { name: "Abbrechen" })).toBeTruthy();
  });

  it("opens the advanced search with a click on Erweiterte Suche", async () => {
    const user = userEvent.setup();
    renderText();
    await user.click(screen.getByRole("button", { name: "Erweiterte Suche" }));
    expect(onAdvancedSearch).toHaveBeenCalledTimes(1);
    expect(onCancel).not.toHaveBeenCalled();
  });

  it("opens the advanced search with Enter, as the focused default button", async () => {
    const user = userEvent.setup();
    renderEan();
    await user.keyboard("{Enter}");
    expect(onAdvancedSearch).toHaveBeenCalledTimes(1);
  });

  it("cancels with Abbrechen and with Escape", async () => {
    const user = userEvent.setup();
    renderEan();
    await user.click(screen.getByRole("button", { name: "Abbrechen" }));
    expect(onCancel).toHaveBeenCalledTimes(1);
    await user.keyboard("{Escape}");
    expect(onCancel).toHaveBeenCalledTimes(2);
    expect(onAdvancedSearch).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    const { container } = renderEan();
    expect((await axe(container)).violations).toEqual([]);
  });
});
