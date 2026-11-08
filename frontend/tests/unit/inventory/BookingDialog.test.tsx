import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import type { BookingPreview, InventoryRun } from "../../../src/sections/inventory/types";
import { BookingDialog, type BookingOutcome } from "../../../src/sections/inventory/BookingDialog";

// Contract (specs/007-inventur/contracts/ui-routes.md, "Evaluation page / Dialogs", "Differenzen ausbuchen"; tasks
// T063, T069, T071).
//
// Props of `BookingDialog` (defined here for the implementer, src/sections/inventory/BookingDialog.tsx):
//   run: InventoryRun                                   the closed run (its location names the negative-stock warning)
//   preview: BookingPreview                             what booking would do now (from GET …/booking-preview)
//   onConfirm: () => Promise<BookingOutcome>            "Differenzen ausbuchen"; the parent sends POST …/book with
//                                                       expectedArticleCount / expectedValueChange and If-Match
//   onCancel: () => void                                "Abbrechen"
//   type BookingOutcome =
//     | { kind: "booked" }                              the parent closes the dialog and reloads the run
//     | { kind: "changed"; preview: BookingPreview }    409 bookingChanged: the dialog replaces its numbers with `preview`
//     | { kind: "failed" }                              any other refusal or network failure: the dialog stays open
// The component is mounted while it is open. It renders a `role="alertdialog"`.
//
// Texts (binding):
//   - "{n} Artikel werden korrigiert. Der Bestandswert ändert sich um {±€}."
//   - "Danach kann die Inventur nicht mehr geöffnet werden."
//   - only when `negativeStock` is not empty, an amber warning: "Bei folgenden Artikeln wird der Bestand in „{Lagerort}“
//     durch spätere Bewegungen negativ:" and "{Artikel}: niedrigster Bestand {Menge}".
//   - confirm "Differenzen ausbuchen" (filled, red), "Abbrechen".
//   - `changed`: the numbers are replaced and the note "Die Zahlen haben sich geändert. Bitte erneut bestätigen."
//     is shown; the confirm button stays for a new confirmation.

const run: InventoryRun = {
  id: "0195f6a0-0000-7000-8000-000000000021",
  location: { id: "00000000-0000-0000-0000-0000000000e1", name: "Laden", isActive: true },
  inventoryDate: "2026-12-31",
  status: "closed",
  articleCount: 5,
  inventoryValue: 60.9,
  closableFrom: "2027-01-01",
  etag: '"r-1-v4"',
};

const preview: BookingPreview = {
  articleCount: 3,
  valueChange: 13.1,
  negativeStock: [],
};

const withNegative: BookingPreview = {
  articleCount: 3,
  valueChange: -7.3,
  negativeStock: [
    {
      article: { id: "0195f6a0-0000-7000-8000-000000000041", name: "Kerzenhalter Eiche" },
      lowestStock: -1,
    },
  ],
};

function renderDialog(
  props: Partial<{
    preview: BookingPreview;
    onConfirm: () => Promise<unknown>;
    onCancel: () => void;
  }> = {},
) {
  // The mocks the dialog actually receives: the overrides from `props` when given, otherwise the defaults.
  const onConfirm = props.onConfirm ?? vi.fn().mockResolvedValue({ kind: "booked" });
  const onCancel = props.onCancel ?? vi.fn();
  render(
    <BookingDialog
      run={run}
      preview={props.preview ?? preview}
      onConfirm={onConfirm as () => Promise<BookingOutcome>}
      onCancel={onCancel}
    />,
  );
  return { onConfirm, onCancel };
}

const dialog = () => screen.getByRole("alertdialog");

describe("BookingDialog: content", () => {
  it("names the article count and the signed value change", () => {
    renderDialog();

    expect(dialog().textContent).toContain(
      "3 Artikel werden korrigiert. Der Bestandswert ändert sich um +13,10 €.",
    );
  });

  it("shows a negative value change with a minus sign", () => {
    renderDialog({ preview: withNegative });

    expect(dialog().textContent).toContain(
      "3 Artikel werden korrigiert. Der Bestandswert ändert sich um −7,30 €.",
    );
  });

  it("states that the run cannot be opened again after booking", () => {
    renderDialog();

    expect(dialog().textContent).toContain("Danach kann die Inventur nicht mehr geöffnet werden.");
  });

  it("offers the confirm Differenzen ausbuchen and Abbrechen", () => {
    renderDialog();
    const scope = within(dialog());

    expect(scope.getByRole("button", { name: "Differenzen ausbuchen" })).toBeTruthy();
    expect(scope.getByRole("button", { name: "Abbrechen" })).toBeTruthy();
  });

  it("shows no negative-stock warning when no article would go below 0", () => {
    renderDialog();

    expect(dialog().textContent).not.toContain("werden durch spätere Bewegungen negativ");
  });

  it("shows the amber negative-stock list with the lowest stock per article when present", () => {
    renderDialog({ preview: withNegative });
    const scope = within(dialog());

    expect(
      scope.getByText(
        "Bei folgenden Artikeln wird der Bestand in „Laden“ durch spätere Bewegungen negativ:",
      ),
    ).toBeTruthy();
    expect(scope.getByText("Kerzenhalter Eiche: niedrigster Bestand −1")).toBeTruthy();
  });
});

describe("BookingDialog: confirmation", () => {
  it("confirms once on Differenzen ausbuchen and cancels on Abbrechen", async () => {
    const { onConfirm, onCancel } = renderDialog();

    await userEvent.click(within(dialog()).getByRole("button", { name: "Differenzen ausbuchen" }));
    expect(onConfirm).toHaveBeenCalledTimes(1);
    expect(onCancel).not.toHaveBeenCalled();

    await userEvent.click(within(dialog()).getByRole("button", { name: "Abbrechen" }));
    expect(onCancel).toHaveBeenCalledTimes(1);
  });

  it("does not show the change note after a booked outcome (the parent closes the dialog)", async () => {
    const { onConfirm } = renderDialog({
      onConfirm: vi.fn().mockResolvedValue({ kind: "booked" }),
    });

    await userEvent.click(within(dialog()).getByRole("button", { name: "Differenzen ausbuchen" }));
    await waitFor(() => expect(onConfirm).toHaveBeenCalled());
    expect(dialog().textContent).not.toContain("Die Zahlen haben sich geändert");
  });
});

describe("BookingDialog: bookingChanged", () => {
  it("replaces the numbers with the new preview and asks for a new confirmation", async () => {
    const changedPreview: BookingPreview = {
      articleCount: 4,
      valueChange: 15.5,
      negativeStock: [],
    };
    const onConfirm = vi.fn().mockResolvedValue({ kind: "changed", preview: changedPreview });
    renderDialog({ onConfirm });

    await userEvent.click(within(dialog()).getByRole("button", { name: "Differenzen ausbuchen" }));

    await waitFor(() =>
      expect(dialog().textContent).toContain(
        "4 Artikel werden korrigiert. Der Bestandswert ändert sich um +15,50 €.",
      ),
    );
    expect(dialog().textContent).not.toContain("3 Artikel werden korrigiert");
    expect(dialog().textContent).toContain(
      "Die Zahlen haben sich geändert. Bitte erneut bestätigen.",
    );
    expect(within(dialog()).getByRole("button", { name: "Differenzen ausbuchen" })).toBeTruthy();
  });

  it("shows the negative-stock warning of the new preview when it has one", async () => {
    const onConfirm = vi.fn().mockResolvedValue({ kind: "changed", preview: withNegative });
    renderDialog({ onConfirm });

    await userEvent.click(within(dialog()).getByRole("button", { name: "Differenzen ausbuchen" }));

    await waitFor(() =>
      expect(screen.getByText("Kerzenhalter Eiche: niedrigster Bestand −1")).toBeTruthy(),
    );
  });
});

describe("BookingDialog: accessibility", () => {
  it("has no axe violations with and without the negative-stock warning", async () => {
    const { unmount } = render(
      <BookingDialog run={run} preview={withNegative} onConfirm={vi.fn()} onCancel={vi.fn()} />,
    );
    expect((await axe(dialog())).violations).toEqual([]);
    unmount();

    render(<BookingDialog run={run} preview={preview} onConfirm={vi.fn()} onCancel={vi.fn()} />);
    expect((await axe(dialog())).violations).toEqual([]);
  });
});
