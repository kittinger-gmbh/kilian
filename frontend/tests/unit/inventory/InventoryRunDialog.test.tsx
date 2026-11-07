import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { ConflictError } from "../../../src/api/client";
import type { InventoryRunDetails } from "../../../src/sections/inventory/types";
import { InventoryRunDialog } from "../../../src/sections/inventory/InventoryRunDialog";
import { chooseOption } from "../selectHelpers";
import { setViewport } from "../shellTestUtils";

// Contract (specs/006-inventur/contracts/ui-routes.md, "Run dialog"):
//   - Form dialog "Neue Inventur" / "Inventur bearbeiten" with **Lagerort** (searchable select of the active
//     locations, required) and **Stichtag** (date input, required); buttons "Anlegen"/"Speichern" and "Abbrechen".
//   - With entries (`hasEntries`) both are read-only with the note "Ort und Stichtag sind festgelegt, sobald
//     gezählt wurde.".
//   - Refusals: `runExists` and `dateNotAfterBooked` (and `locked`) become the German messages of the contract.
//   - Required-field messages are not in the contract table; the wording used here is "Bitte einen Lagerort
//     wählen." and "Bitte einen Stichtag eingeben.".

const locations = [
  { id: "s1", name: "Laden", isActive: true },
  { id: "s2", name: "Lager", isActive: true },
];

const detailsWithEntries: InventoryRunDetails = {
  id: "r-1",
  location: locations[0]!,
  inventoryDate: "2026-12-31",
  status: "open",
  articleCount: 2,
  inventoryValue: 10,
  etag: '"r-1-v1"',
  stichzeitpunkt: "2026-12-31T23:59:59.9999999+01:00",
  cutoffPassed: false,
  closableFrom: "2027-01-01",
  hasEntries: true,
  movement: null,
  created: { at: "2026-12-01T10:00:00+01:00", by: "Erika Muster" },
  lastChanged: { at: "2026-12-01T10:00:00+01:00", by: "Erika Muster" },
  booked: null,
};

function renderDialog(props: Partial<Parameters<typeof InventoryRunDialog>[0]> = {}) {
  const onClose = vi.fn();
  const onSubmit = vi.fn().mockResolvedValue({ kind: "saved" });
  const utils = render(
    <InventoryRunDialog
      open
      mode="add"
      locations={locations}
      onClose={onClose}
      onSubmit={onSubmit}
      {...props}
    />,
  );
  return { ...utils, onClose, onSubmit };
}

const dialog = () => screen.getByRole("dialog");
const dateField = (container: HTMLElement) =>
  container.querySelector<HTMLInputElement>('input[type="date"]');

describe("InventoryRunDialog (US1)", () => {
  it("shows the add title, both fields and the buttons Anlegen and Abbrechen", () => {
    setViewport(false);
    const { container } = renderDialog();

    expect(screen.getByRole("dialog", { name: "Neue Inventur" })).toBeTruthy();
    expect(screen.getByRole("combobox", { name: /Lagerort/ })).toBeTruthy();
    expect(within(dialog()).getByLabelText("Stichtag")).toBeTruthy();
    expect(dateField(container)).not.toBeNull();
    expect(screen.getByRole("button", { name: "Anlegen" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Abbrechen" })).toBeTruthy();
  });

  it("requires Lagerort and Stichtag and reports them at the field without submitting", async () => {
    setViewport(false);
    const { onSubmit } = renderDialog();

    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    expect(screen.getByText("Bitte einen Lagerort wählen.")).toBeTruthy();
    expect(screen.getByText("Bitte einen Stichtag eingeben.")).toBeTruthy();
    expect(screen.getByRole("combobox", { name: /Lagerort/ }).getAttribute("aria-invalid")).toBe(
      "true",
    );
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("saves the chosen location and the Stichtag and closes after success", async () => {
    setViewport(false);
    const { container, onSubmit, onClose } = renderDialog();

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Lager");
    fireEvent.change(dateField(container)!, { target: { value: "2026-12-31" } });
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    await waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(onSubmit.mock.calls[0]![0]).toEqual({ locationId: "s2", inventoryDate: "2026-12-31" });
  });

  it("maps runExists to the message naming the existing run's location and Stichtag", async () => {
    setViewport(false);
    const error = new ConflictError({
      code: "runExists",
      run: { id: "r-9", location: locations[0]!, inventoryDate: "2026-12-31" },
    });
    const { container, onClose } = renderDialog({
      onSubmit: vi.fn().mockResolvedValue({ kind: "refused", error }),
    });

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Laden");
    fireEvent.change(dateField(container)!, { target: { value: "2026-12-31" } });
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    await waitFor(() =>
      expect(screen.getByRole("alert").textContent).toContain(
        "Für „Laden“ gibt es bereits die Inventur zum 31.12.2026.",
      ),
    );
    expect(onClose).not.toHaveBeenCalled();
  });

  it("maps dateNotAfterBooked to the message naming the last booked Stichtag", async () => {
    setViewport(false);
    const error = new ConflictError({ code: "dateNotAfterBooked", lastBookedDate: "2026-11-30" });
    const { container } = renderDialog({
      onSubmit: vi.fn().mockResolvedValue({ kind: "refused", error }),
    });

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Laden");
    fireEvent.change(dateField(container)!, { target: { value: "2026-11-15" } });
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    await waitFor(() =>
      expect(screen.getByRole("alert").textContent).toContain(
        "Der Stichtag muss nach dem 30.11.2026 liegen, dem Stichtag der letzten ausgebuchten Inventur für „Laden“.",
      ),
    );
  });

  it("shows location and Stichtag read-only with the locked note once the run has entries", async () => {
    setViewport(false);
    const { container } = renderDialog({
      mode: "edit",
      runId: "r-1",
      loadRun: vi.fn().mockResolvedValue(detailsWithEntries),
    });

    expect(
      await screen.findByText("Ort und Stichtag sind festgelegt, sobald gezählt wurde."),
    ).toBeTruthy();
    expect(screen.getByRole("dialog", { name: "Inventur bearbeiten" })).toBeTruthy();
    expect(screen.queryByRole("combobox")).toBeNull();
    expect(dateField(container)).toBeNull();
    expect(screen.getByText("Laden")).toBeTruthy();
    expect(screen.getByText("31.12.2026")).toBeTruthy();
  });

  it("sends If-Match with the run's ETag when editing", async () => {
    setViewport(false);
    const { onSubmit } = renderDialog({
      mode: "edit",
      runId: "r-1",
      loadRun: vi.fn().mockResolvedValue({ ...detailsWithEntries, hasEntries: false }),
    });

    await screen.findByRole("combobox", { name: /Lagerort/ });
    await userEvent.click(screen.getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(onSubmit).toHaveBeenCalled());
    expect(onSubmit.mock.calls[0]![1]).toBe('"r-1-v1"');
  });

  it("cancels with Escape and sends nothing", async () => {
    setViewport(false);
    const { onClose, onSubmit } = renderDialog();

    await userEvent.keyboard("{Escape}");

    expect(onClose).toHaveBeenCalled();
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("has no axe violations in the add and the locked edit state", async () => {
    setViewport(false);
    const { container, unmount } = renderDialog();
    expect((await axe(document.body)).violations).toEqual([]);
    unmount();

    renderDialog({
      mode: "edit",
      runId: "r-1",
      loadRun: vi.fn().mockResolvedValue(detailsWithEntries),
    });
    await screen.findByText("Ort und Stichtag sind festgelegt, sobald gezählt wurde.");
    expect((await axe(container.ownerDocument.body)).violations).toEqual([]);
  });
});
