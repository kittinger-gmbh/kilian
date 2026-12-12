import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { DuplicateDialog } from "../../../src/sections/customers/DuplicateDialog";
import { setViewport } from "../shellTestUtils";

// Contract (specs/015-customer-management/contracts/ui-routes.md, "Customer form"):
//   - Dialog "Möglicher Doppeleintrag", shown on save when the duplicate check returns matches. It never blocks.
//   - Sections "Gleicher Name und Ort" (byName) and "Gleiche Adresse" (byAddress); a section without matches is absent.
//   - Each match: name, street and house number, PLZ and Ort (no email or phone), linked to the customer in a new tab.
//   - Actions "Trotzdem speichern" (primary, confirms) and "Abbrechen" (cancels).

const first = {
  id: "0195f6a0-0000-7000-8000-000000000009",
  displayName: "Muster Erika",
  plz: "1010",
  place: "Wien",
  street: "Hauptstraße",
  houseNumber: "12",
};
const second = {
  id: "0195f6a0-0000-7000-8000-00000000000a",
  displayName: "Berger Anna",
  plz: "1010",
  place: "Wien",
  street: "Hauptstraße",
  houseNumber: "12",
};

function renderDialog(
  overrides: Partial<{
    open: boolean;
    byName: unknown[];
    byAddress: unknown[];
    onConfirm: () => void;
    onCancel: () => void;
  }> = {},
) {
  const props = {
    open: true,
    byName: [first],
    byAddress: [second],
    onConfirm: vi.fn(),
    onCancel: vi.fn(),
    ...overrides,
  };
  render(<DuplicateDialog {...(props as Parameters<typeof DuplicateDialog>[0])} />);
  return props;
}

describe("DuplicateDialog (FR-008)", () => {
  beforeEach(() => {
    setViewport(false);
  });
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("is titled 'Möglicher Doppeleintrag' and shows both kinds of matches", () => {
    renderDialog();

    const dialog = screen.getByRole("dialog", { name: "Möglicher Doppeleintrag" });
    expect(within(dialog).getByText("Gleicher Name und Ort")).toBeTruthy();
    expect(within(dialog).getByText("Gleiche Adresse")).toBeTruthy();
    expect(within(dialog).getByText(/Muster Erika/)).toBeTruthy();
    expect(within(dialog).getByText(/Berger Anna/)).toBeTruthy();
  });

  it("shows each match with its address (PLZ and Ort) and no email or phone", () => {
    renderDialog({ byAddress: [], byName: [first] });

    const dialog = screen.getByRole("dialog", { name: "Möglicher Doppeleintrag" });
    expect(dialog.textContent).toMatch(/Hauptstraße\s*12/);
    expect(dialog.textContent).toMatch(/1010\s*Wien/);
    expect(dialog.textContent).not.toMatch(/@|\+43/);
  });

  it("omits the section of a kind without matches", () => {
    renderDialog({ byAddress: [] });

    expect(screen.getByText("Gleicher Name und Ort")).toBeTruthy();
    expect(screen.queryByText("Gleiche Adresse")).toBeNull();
  });

  it("links every match to its customer in a new tab", () => {
    renderDialog();

    const link = screen.getByRole("link", { name: /Muster Erika/ });
    expect(link.getAttribute("href")).toBe(`/kunden/${first.id}`);
    expect(link.getAttribute("target")).toBe("_blank");
    expect(link.getAttribute("rel") ?? "").toContain("noopener");
  });

  it("confirms with 'Trotzdem speichern' and cancels with 'Abbrechen'", async () => {
    const props = renderDialog();

    await userEvent.click(screen.getByRole("button", { name: "Abbrechen" }));
    expect(props.onCancel).toHaveBeenCalledTimes(1);
    expect(props.onConfirm).not.toHaveBeenCalled();

    await userEvent.click(screen.getByRole("button", { name: "Trotzdem speichern" }));
    expect(props.onConfirm).toHaveBeenCalledTimes(1);
  });

  it("renders nothing while closed", () => {
    renderDialog({ open: false });

    expect(screen.queryByRole("dialog", { name: "Möglicher Doppeleintrag" })).toBeNull();
  });

  it("has no accessibility violations", async () => {
    renderDialog();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
