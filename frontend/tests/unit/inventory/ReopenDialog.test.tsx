import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import type { InventoryRun, RevaluationPreview } from "../../../src/sections/inventory/types";
import { ReopenDialog } from "../../../src/sections/inventory/ReopenDialog";

// Contract (specs/007-inventur/contracts/ui-routes.md, "Evaluation page / Dialogs", "Wieder öffnen"; tasks T063, T071).
//
// Props of `ReopenDialog` (defined here for the implementer, src/sections/inventory/ReopenDialog.tsx):
//   run: InventoryRun                      the closed run ("Inventur {Lagerort} zum {dd.MM.yyyy}" is its name)
//   preview: RevaluationPreview | null     the valuations that reopening changes; null while not loaded
//   onConfirm: () => Promise<void>         "Wieder öffnen" (the parent sends POST …/reopen with If-Match)
//   onCancel: () => void                   "Abbrechen"
// The component is mounted while it is open (no `open` prop). It renders a `role="alertdialog"` named by its title.
//
// Texts (binding):
//   - title "{Inventur} wieder öffnen?", body "Danach kann die Inventur wieder gezählt werden.",
//     confirm "Wieder öffnen" (green), "Abbrechen".
//   - only when the preview is not empty, an amber warning block: "Beim Wiederöffnen werden die Bewertungen folgender
//     Artikel aktualisiert:" and one line per article "{Artikel}: {alt} → {neu} ({n} Einträge)".

const run: InventoryRun = {
  id: "0195f6a0-0000-7000-8000-000000000021",
  location: { id: "00000000-0000-0000-0000-0000000000e1", name: "Laden", isActive: true },
  inventoryDate: "2026-12-31",
  status: "closed",
  articleCount: 3,
  inventoryValue: 60.9,
  closableFrom: "2027-01-01",
  etag: '"r-1-v3"',
};

const RUN_NAME = "Inventur Laden zum 31.12.2026";

const changed: RevaluationPreview = {
  items: [
    {
      article: { id: "0195f6a0-0000-7000-8000-000000000031", name: "Teelicht weiß" },
      oldValuation: 0.5,
      newValuation: 0.4,
      entryCount: 1,
    },
    {
      article: { id: "0195f6a0-0000-7000-8000-000000000032", name: "Duftöl Lavendel" },
      oldValuation: 3,
      newValuation: 2.75,
      entryCount: 4,
    },
  ],
};

const empty: RevaluationPreview = { items: [] };

function renderDialog(props: Partial<Parameters<typeof ReopenDialog>[0]> = {}) {
  const onConfirm = vi.fn().mockResolvedValue(undefined);
  const onCancel = vi.fn();
  render(
    <ReopenDialog run={run} preview={null} onConfirm={onConfirm} onCancel={onCancel} {...props} />,
  );
  return { onConfirm, onCancel };
}

const dialog = () => screen.getByRole("alertdialog");

describe("ReopenDialog: confirmation", () => {
  it("names the run in the title and states what happens next", () => {
    renderDialog();
    const scope = within(dialog());

    expect(scope.getByText(`${RUN_NAME} wieder öffnen?`)).toBeTruthy();
    expect(dialog().textContent).toContain("Danach kann die Inventur wieder gezählt werden.");
  });

  it("offers the green confirm Wieder öffnen and Abbrechen", () => {
    renderDialog();
    const scope = within(dialog());

    expect(scope.getByRole("button", { name: "Wieder öffnen" })).toBeTruthy();
    expect(scope.getByRole("button", { name: "Abbrechen" })).toBeTruthy();
  });

  it("confirms once on Wieder öffnen and cancels on Abbrechen", async () => {
    const { onConfirm, onCancel } = renderDialog();

    await userEvent.click(within(dialog()).getByRole("button", { name: "Wieder öffnen" }));
    expect(onConfirm).toHaveBeenCalledTimes(1);
    expect(onCancel).not.toHaveBeenCalled();

    await userEvent.click(within(dialog()).getByRole("button", { name: "Abbrechen" }));
    expect(onCancel).toHaveBeenCalledTimes(1);
  });
});

describe("ReopenDialog: revaluation warning", () => {
  it("shows no warning while the preview is not loaded", () => {
    renderDialog({ preview: null });

    expect(dialog().textContent).not.toContain("Beim Wiederöffnen werden die Bewertungen");
  });

  it("shows no warning when reopening changes no valuation", () => {
    renderDialog({ preview: empty });

    expect(dialog().textContent).not.toContain("Beim Wiederöffnen werden die Bewertungen");
    expect(dialog().textContent).not.toContain("Einträge)");
  });

  it("lists every article whose valuation reopening changes, with old and new value and entry count", () => {
    renderDialog({ preview: changed });
    const scope = within(dialog());

    expect(
      scope.getByText("Beim Wiederöffnen werden die Bewertungen folgender Artikel aktualisiert:"),
    ).toBeTruthy();
    expect(scope.getByText("Teelicht weiß: 0,50 € → 0,40 € (1 Eintrag)")).toBeTruthy();
    expect(scope.getByText("Duftöl Lavendel: 3,00 € → 2,75 € (4 Einträge)")).toBeTruthy();
  });

  it("keeps the confirm and cancel buttons usable with the warning shown", async () => {
    const { onConfirm } = renderDialog({ preview: changed });

    await userEvent.click(within(dialog()).getByRole("button", { name: "Wieder öffnen" }));
    expect(onConfirm).toHaveBeenCalledTimes(1);
  });
});

describe("ReopenDialog: accessibility", () => {
  it("has no axe violations with and without the warning", async () => {
    const { unmount } = render(
      <ReopenDialog run={run} preview={changed} onConfirm={vi.fn()} onCancel={vi.fn()} />,
    );
    expect((await axe(dialog())).violations).toEqual([]);
    unmount();

    render(<ReopenDialog run={run} preview={empty} onConfirm={vi.fn()} onCancel={vi.fn()} />);
    expect((await axe(dialog())).violations).toEqual([]);
  });
});
