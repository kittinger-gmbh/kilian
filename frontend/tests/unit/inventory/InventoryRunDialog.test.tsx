import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { AccountInfo } from "@azure/msal-browser";
import { ConflictError, createApiClient } from "../../../src/api/client";
import type { AuthClient } from "../../../src/auth/authClient";
import type { InventoryRunDetails } from "../../../src/sections/inventory/types";
import { InventoryRunDialog } from "../../../src/sections/inventory/InventoryRunDialog";
import { writeRun, type RunInput } from "../../../src/sections/inventory/runApi";
import { chooseOption } from "../selectHelpers";
import { setViewport } from "../shellTestUtils";

// Add mode defaults the Stichtag to today; a fixed day keeps the expectations stable.
vi.mock("../../../src/sections/inventory/runApi", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../../../src/sections/inventory/runApi")>()),
  todayIso: () => "2026-11-07",
}));

// Contract (specs/007-inventur/contracts/ui-routes.md, "Run dialog"):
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

  it("prefills today's date in add mode", () => {
    setViewport(false);
    const { container } = renderDialog();

    expect(dateField(container)!.value).toBe("2026-11-07");
  });

  it("submits today's default when the Stichtag is not changed", async () => {
    setViewport(false);
    const { onSubmit, onClose } = renderDialog();

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Lager");
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    await waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(onSubmit.mock.calls[0]![0]).toEqual({ locationId: "s2", inventoryDate: "2026-11-07" });
  });

  it("reads the Stichtag from the input when its value was set without an input event", async () => {
    setViewport(false);
    const { container, onSubmit, onClose } = renderDialog();

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Lager");
    dateField(container)!.value = "2026-11-15";
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    await waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(onSubmit.mock.calls[0]![0]).toEqual({ locationId: "s2", inventoryDate: "2026-11-15" });
  });

  it("requires a Stichtag once the user clears the prefilled date, and submits nothing", async () => {
    setViewport(false);
    const { container, onSubmit } = renderDialog();

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Laden");
    fireEvent.change(dateField(container)!, { target: { value: "" } });
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    expect(screen.queryByText("Bitte einen Lagerort wählen.")).toBeNull();
    expect(screen.getByText("Bitte einen Stichtag eingeben.")).toBeTruthy();
    expect(dateField(container)!.getAttribute("aria-invalid")).toBe("true");
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("requires a location and reports it at the field without submitting", async () => {
    setViewport(false);
    const { onSubmit } = renderDialog();

    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    expect(screen.getByText("Bitte einen Lagerort wählen.")).toBeTruthy();
    expect(screen.queryByText("Bitte einen Stichtag eingeben.")).toBeNull();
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

  // The real wire shape: the server's 409 ProblemDetails (contract InventoryRefusal) through the API client and writeRun.
  describe("with the server's 409 ProblemDetails", () => {
    const problemResponse = (body: unknown) =>
      new Response(JSON.stringify({ status: 409, traceId: "t", ...(body as object) }), {
        status: 409,
        headers: { "Content-Type": "application/problem+json" },
      });

    function submitVia(body: unknown) {
      vi.stubGlobal("fetch", vi.fn().mockResolvedValue(problemResponse(body)));
      const auth = {
        acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
        loginRedirect: vi.fn(),
      } as unknown as AuthClient;
      const api = createApiClient({
        auth,
        account: { homeAccountId: "h" } as AccountInfo,
        scopes: ["scope"],
        onSessionExpired: vi.fn(),
      });
      return vi.fn((input: RunInput) => writeRun(api, "POST", "/api/inventory-runs", input));
    }

    afterEach(() => {
      vi.unstubAllGlobals();
    });

    it("shows the runExists message, not the Stichtag field error", async () => {
      setViewport(false);
      const onSubmit = submitVia({
        code: "runExists",
        run: { id: "r-9", location: locations[0], inventoryDate: "2026-12-31" },
      });
      const { container, onClose } = renderDialog({ onSubmit });

      await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Laden");
      fireEvent.change(dateField(container)!, { target: { value: "2026-12-31" } });
      await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(
          "Für „Laden“ gibt es bereits die Inventur zum 31.12.2026.",
        ),
      );
      expect(screen.queryByText("Bitte einen Stichtag eingeben.")).toBeNull();
      expect(onClose).not.toHaveBeenCalled();
    });

    it("shows the dateNotAfterBooked message with the last booked Stichtag", async () => {
      setViewport(false);
      const onSubmit = submitVia({ code: "dateNotAfterBooked", lastBookedDate: "2026-11-30" });
      const { container } = renderDialog({ onSubmit });

      await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Laden");
      fireEvent.change(dateField(container)!, { target: { value: "2026-11-15" } });
      await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(
          "Der Stichtag muss nach dem 30.11.2026 liegen, dem Stichtag der letzten ausgebuchten Inventur für „Laden“.",
        ),
      );
      expect(screen.queryByText("Bitte einen Stichtag eingeben.")).toBeNull();
    });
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

  it("shows the existing run at the location as soon as it is chosen, even without a date, and sends nothing", async () => {
    setViewport(false);
    const { onSubmit } = renderDialog({
      unbookedRuns: [{ locationId: "s1", locationName: "Laden", inventoryDate: "2026-12-31" }],
    });

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Laden");

    expect(
      screen.getByText("Für „Laden“ gibt es bereits die Inventur zum 31.12.2026."),
    ).toBeTruthy();
    expect(screen.getByRole("combobox", { name: /Lagerort/ }).getAttribute("aria-invalid")).toBe(
      "true",
    );

    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    expect(onSubmit).not.toHaveBeenCalled();
    expect(
      screen.getByText("Für „Laden“ gibt es bereits die Inventur zum 31.12.2026."),
    ).toBeTruthy();
  });

  it("does not block a location without an unbooked run", async () => {
    setViewport(false);
    const { container, onSubmit, onClose } = renderDialog({
      unbookedRuns: [{ locationId: "s1", locationName: "Laden", inventoryDate: "2026-12-31" }],
    });

    await chooseOption(screen.getByRole("combobox", { name: /Lagerort/ }), "Lager");

    expect(screen.queryByText(/gibt es bereits die Inventur/)).toBeNull();
    fireEvent.change(dateField(container)!, { target: { value: "2026-12-31" } });
    await userEvent.click(screen.getByRole("button", { name: "Anlegen" }));

    await waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(onSubmit.mock.calls[0]![0]).toEqual({ locationId: "s2", inventoryDate: "2026-12-31" });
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
