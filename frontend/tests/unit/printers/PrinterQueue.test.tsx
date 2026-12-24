import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { PrinterQueue } from "../../../src/sections/printers/PrinterQueue";
import type { PrinterDetails } from "../../../src/sections/printers/types";
import { text } from "../detailsTestUtils";
import { AuthWrapper } from "../labels/labelTestUtils";

// Contract: ui-routes.md "Queue (both pages)": table "Übergeben um", "Etiketten", "Zustand" (text states); "und {n} weitere
// Aufträge"; empty "Keine Aufträge in der Warteschlange."; not connected "Warteschlange nicht verfügbar – Drucker nicht
// verbunden." with the clear action disabled; "Warteschlange leeren" disabled when empty or unavailable.

const today = (hour: number, minute: number, second: number) => {
  const d = new Date();
  d.setHours(hour, minute, second, 0);
  return d.toISOString();
};

const yesterday = () => {
  const d = new Date();
  d.setDate(d.getDate() - 1);
  d.setHours(9, 0, 0, 0);
  return d.toISOString();
};

const base: PrinterDetails = {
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
  queue: [],
  queueMore: 0,
} as unknown as PrinterDetails;

const withQueue = (over: Partial<PrinterDetails>): PrinterDetails => ({ ...base, ...over });

const clearButton = () => screen.getByRole("button", { name: "Warteschlange leeren" });

describe("PrinterQueue", () => {
  it("shows one row per entry with its time, label count and state text", () => {
    render(
      <PrinterQueue
        printer={withQueue({
          queue: [
            { handedOverAt: today(10, 15, 2), labelCount: 24, state: "waiting" },
            { handedOverAt: today(10, 16, 0), labelCount: 3, state: "printing" },
            { handedOverAt: today(10, 17, 0), labelCount: 1, state: "error" },
          ],
        })}
        canClear
        onMessage={() => {}}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    const table = screen.getByRole("table", { name: "Warteschlange" });
    expect(within(table).getByRole("columnheader", { name: "Übergeben um" })).toBeTruthy();
    const rows = within(table).getAllByRole("row").slice(1);
    expect(rows).toHaveLength(3);
    expect(text(rows[0]!)).toContain("10:15:02");
    expect(text(rows[0]!)).toContain("Wartet");
    expect(text(rows[1]!)).toContain("Druckt");
    expect(text(rows[2]!)).toContain("Fehler");
  });

  it("shows the date for an entry that was handed over on another day", () => {
    const d = new Date(yesterday());
    const day = `${String(d.getDate()).padStart(2, "0")}.${String(d.getMonth() + 1).padStart(2, "0")}.${d.getFullYear()}`;
    render(
      <PrinterQueue
        printer={withQueue({
          queue: [{ handedOverAt: yesterday(), labelCount: 2, state: "waiting" }],
        })}
        canClear={false}
        onMessage={() => {}}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    expect(screen.getByText(new RegExp(`${day} 09:00:00`))).toBeTruthy();
  });

  it("names a receipt entry as Beleg and its Kassa instead of a label count (feature 012)", () => {
    render(
      <PrinterQueue
        printer={withQueue({
          model: "TSP143",
          type: "receipt",
          queue: [
            {
              handedOverAt: today(10, 15, 2),
              receipt: "Beleg ft1A3#42 – Kassa 1",
              state: "waiting",
            },
          ],
        })}
        canClear={false}
        onMessage={() => {}}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    const table = screen.getByRole("table", { name: "Warteschlange" });
    const rows = within(table).getAllByRole("row").slice(1);
    expect(text(rows[0]!)).toContain("Beleg ft1A3#42 – Kassa 1");
    expect(text(rows[0]!)).toContain("Wartet");
    expect(text(rows[0]!)).not.toMatch(/\d+ Etiketten/);
  });

  it("names the entries beyond the listed ones", () => {
    render(
      <PrinterQueue
        printer={withQueue({
          queue: [{ handedOverAt: today(10, 15, 2), labelCount: 24, state: "waiting" }],
          queueMore: 2,
        })}
        canClear
        onMessage={() => {}}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    expect(screen.getByText("und 2 weitere Aufträge")).toBeTruthy();
  });

  it("says that the queue is empty and disables the clear action", () => {
    render(
      <PrinterQueue printer={withQueue({})} canClear onMessage={() => {}} onChanged={() => {}} />,
      { wrapper: AuthWrapper },
    );

    expect(screen.getByText("Keine Aufträge in der Warteschlange.")).toBeTruthy();
    expect((clearButton() as HTMLButtonElement).disabled).toBe(true);
  });

  it("says that the queue is not available while the printer is not connected", () => {
    render(
      <PrinterQueue
        printer={withQueue({ status: "notConnected", available: false, queue: [] })}
        canClear
        onMessage={() => {}}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    expect(
      screen.getByText("Warteschlange nicht verfügbar – Drucker nicht verbunden."),
    ).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
    expect((clearButton() as HTMLButtonElement).disabled).toBe(true);
  });

  it("enables the clear action when entries exist and opens the confirm", async () => {
    const onMessage = vi.fn();
    render(
      <PrinterQueue
        printer={withQueue({
          queue: [{ handedOverAt: today(10, 15, 2), labelCount: 24, state: "waiting" }],
        })}
        canClear
        onMessage={onMessage}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    expect((clearButton() as HTMLButtonElement).disabled).toBe(false);
    await userEvent.click(clearButton());
    expect(screen.getByRole("alertdialog", { name: "Warteschlange leeren?" })).toBeTruthy();
  });

  it("hides the clear action without printers.queue.clear", () => {
    render(
      <PrinterQueue
        printer={withQueue({
          queue: [{ handedOverAt: today(10, 15, 2), labelCount: 24, state: "waiting" }],
        })}
        canClear={false}
        onMessage={() => {}}
        onChanged={() => {}}
      />,
      { wrapper: AuthWrapper },
    );

    expect(screen.queryByRole("button", { name: "Warteschlange leeren" })).toBeNull();
  });

  it("has no accessibility violations", async () => {
    render(
      <main>
        <PrinterQueue
          printer={withQueue({
            queue: [{ handedOverAt: today(10, 15, 2), labelCount: 24, state: "waiting" }],
            queueMore: 1,
          })}
          canClear
          onMessage={() => {}}
          onChanged={() => {}}
        />
      </main>,
      { wrapper: AuthWrapper },
    );

    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});
