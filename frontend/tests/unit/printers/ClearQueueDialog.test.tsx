import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ClearQueueDialog } from "../../../src/sections/printers/ClearQueueDialog";
import type { PrinterDetails } from "../../../src/sections/printers/types";
import { json, text } from "../detailsTestUtils";
import { AuthWrapper } from "../labels/labelTestUtils";

// Contract: ui-routes.md "Queue": confirm "{n} Aufträge mit {m} Etiketten aus der Warteschlange von „{name}“ entfernen? Bereits
// gedruckte Etiketten bleiben gedruckt." with "Leeren" / "Abbrechen"; results in the status bar: done "{n} Aufträge entfernt.",
// failed, unknown (no answer), 409 "Der Drucker ist nicht verbunden.". POST /api/printers/{id}/queue/clear, no If-Match.

const today = () => {
  const d = new Date();
  d.setHours(10, 15, 0, 0);
  return d.toISOString();
};

const printer = {
  id: "p1",
  name: "Laden",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
  queue: [
    { handedOverAt: today(), labelCount: 24, state: "waiting" },
    { handedOverAt: today(), labelCount: 3, state: "printing" },
  ],
  queueMore: 0,
} as unknown as PrinterDetails;

const fetchMock = vi.fn();

beforeEach(() => {
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

function renderDialog(onDone = vi.fn(), onCancel = vi.fn()) {
  render(
    <AuthWrapper>
      <ClearQueueDialog open printer={printer} onCancel={onCancel} onDone={onDone} />
    </AuthWrapper>,
  );
  return { onDone, onCancel };
}

const confirmButton = (dialog: HTMLElement) =>
  within(dialog).getByRole("button", { name: "Leeren" });

describe("ClearQueueDialog", () => {
  it("names the number of jobs and labels of the queue", async () => {
    renderDialog();

    const dialog = await screen.findByRole("alertdialog", { name: "Warteschlange leeren?" });
    expect(text(dialog)).toContain(
      "2 Aufträge mit 27 Etiketten aus der Warteschlange von „Laden“ entfernen? Bereits gedruckte Etiketten bleiben gedruckt.",
    );
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("clears the queue and reports the removed jobs", async () => {
    fetchMock.mockResolvedValue(json(200, { outcome: "done", removedJobs: 2, removedLabels: 27 }));
    const { onDone } = renderDialog();

    const dialog = await screen.findByRole("alertdialog", { name: "Warteschlange leeren?" });
    await userEvent.click(confirmButton(dialog));

    await waitFor(() =>
      expect(onDone).toHaveBeenCalledWith({ tone: "success", text: "2 Aufträge entfernt." }),
    );
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toContain("/api/printers/p1/queue/clear");
    expect(init?.method).toBe("POST");
  });

  it.each([
    [
      { outcome: "failed" },
      200,
      { tone: "error", text: "Die Warteschlange konnte nicht geleert werden." },
    ],
    [
      { outcome: "unknown" },
      200,
      { tone: "warning", text: "Keine Antwort vom Drucker. Bitte die Warteschlange prüfen." },
    ],
    [
      { status: 409, code: "printerUnavailable" },
      409,
      { tone: "error", text: "Der Drucker ist nicht verbunden." },
    ],
  ])("reports the outcome %j", async (body, status, expected) => {
    fetchMock.mockResolvedValue(json(status, body));
    const { onDone } = renderDialog();

    const dialog = await screen.findByRole("alertdialog", { name: "Warteschlange leeren?" });
    await userEvent.click(confirmButton(dialog));

    await waitFor(() => expect(onDone).toHaveBeenCalledWith(expected));
  });

  it("cancels without a request", async () => {
    const { onCancel } = renderDialog();

    const dialog = await screen.findByRole("alertdialog", { name: "Warteschlange leeren?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Abbrechen" }));

    expect(onCancel).toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
