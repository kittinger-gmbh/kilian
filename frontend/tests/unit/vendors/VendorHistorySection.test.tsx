import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { VendorHistorySection } from "../../../src/sections/admin/vendors/VendorHistory";

// Contract: `VendorHistorySection` (named export of sections/admin/vendors/VendorHistory.tsx) renders
// an h2 `vendors.history.title` and an <ol> with one <li> per entry, newest first. Each <li> has a
// header line "date, time · event von name" followed by one line per changed field. The history is
// loaded as soon as the section is mounted; a failure shows `vendors.history.loadFailed` and a retry
// button; when `refreshKey` changes it is loaded again. The edit dialog has no history any more.

interface HistoryChange {
  field: "name" | "calculationFactor" | "isActive";
  old: string | number | boolean | null;
  new: string | number | boolean | null;
}
interface HistoryEntry {
  id: number;
  event: "Created" | "Changed" | "Deactivated" | "Reactivated" | "Deleted";
  occurredAt: string;
  by: string;
  changes: HistoryChange[];
}

/** Local-time instants so that the expected `dd.MM.yyyy` / `HH:mm` do not depend on the runner's zone. */
const at = (day: number, hour: number, minute: number) =>
  new Date(2026, 2, day, hour, minute).toISOString();

const entries: HistoryEntry[] = [
  {
    id: 4,
    event: "Reactivated",
    occurredAt: at(9, 8, 30),
    by: "Max Beispiel",
    changes: [{ field: "isActive", old: false, new: true }],
  },
  {
    id: 3,
    event: "Deactivated",
    occurredAt: at(8, 7, 15),
    by: "Erika Muster",
    changes: [{ field: "isActive", old: true, new: false }],
  },
  {
    id: 2,
    event: "Changed",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    changes: [
      { field: "name", old: "Papierhaus", new: "PapierHaus" },
      { field: "calculationFactor", old: 2.5, new: 2.8 },
    ],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [
      { field: "name", old: null, new: "Papierhaus" },
      { field: "calculationFactor", old: null, new: 2.5 },
      { field: "isActive", old: null, new: true },
    ],
  },
];

const text = (element: Element) => (element.textContent ?? "").replace(/\s+/g, " ").trim();

describe("VendorHistorySection (US5)", () => {
  it("is expanded, loads at once and lists one entry per action with one line per changed field", async () => {
    const loadHistory = vi.fn().mockResolvedValue(entries);
    render(<VendorHistorySection loadHistory={loadHistory} />);

    expect(
      screen.getByRole("heading", { level: 2, name: t("vendors.history.title") }),
    ).toBeTruthy();
    expect(document.querySelector("details")).toBeNull();
    const rows = await screen.findAllByRole("listitem");
    expect(rows).toHaveLength(4);
    expect(loadHistory).toHaveBeenCalledTimes(1);

    // First child = "date, time · event von name"; every further child = one line per changed field.
    const lines = (row: Element) => Array.from(row.children).map(text);
    expect(lines(rows[0]!)).toEqual([
      "09.03.2026, 08:30 · Reaktiviert von Max Beispiel",
      "Status: Deaktiviert → Aktiv",
    ]);
    expect(lines(rows[1]!)).toEqual([
      "08.03.2026, 07:15 · Deaktiviert von Erika Muster",
      "Status: Aktiv → Deaktiviert",
    ]);
    expect(lines(rows[2]!)).toEqual([
      "04.03.2026, 14:05 · Geändert von Max Beispiel",
      "Name: Papierhaus → PapierHaus",
      "Kalkulation: 2,50 → 2,80",
    ]);
    expect(lines(rows[3]!)).toEqual([
      "01.03.2026, 09:00 · Angelegt von Erika Muster",
      "Name: Papierhaus",
      "Kalkulation: 2,50",
      "Status: Aktiv",
    ]);
    expect(text(rows[3]!)).not.toContain("→");
  });

  it("shows loadFailed after a failure and loads again on 'Erneut versuchen'", async () => {
    const loadHistory = vi
      .fn()
      .mockRejectedValueOnce(new TypeError("offline"))
      .mockResolvedValue(entries);
    render(<VendorHistorySection loadHistory={loadHistory} />);

    expect(await screen.findByText(t("vendors.history.loadFailed"))).toBeTruthy();
    expect(screen.queryByRole("listitem")).toBeNull();

    await userEvent.click(screen.getByRole("button", { name: t("error.retry") }));
    await waitFor(() => expect(screen.getAllByRole("listitem")).toHaveLength(4));
    expect(screen.queryByText(t("vendors.history.loadFailed"))).toBeNull();
    expect(loadHistory).toHaveBeenCalledTimes(2);
  });

  it("reloads when refreshKey changes", async () => {
    const loadHistory = vi.fn().mockResolvedValue(entries);
    const { rerender } = render(<VendorHistorySection loadHistory={loadHistory} refreshKey="a" />);
    await screen.findAllByRole("listitem");
    rerender(<VendorHistorySection loadHistory={loadHistory} refreshKey="b" />);
    await waitFor(() => expect(loadHistory).toHaveBeenCalledTimes(2));
  });

  it("has no axe violations loaded and after a failure", async () => {
    const { container, unmount } = render(
      <VendorHistorySection loadHistory={vi.fn().mockResolvedValue(entries)} />,
    );
    await screen.findAllByRole("listitem");
    expect((await axe(container)).violations).toEqual([]);
    unmount();
    const failed = render(
      <VendorHistorySection loadHistory={vi.fn().mockRejectedValue(new TypeError("x"))} />,
    );
    await screen.findByText(t("vendors.history.loadFailed"));
    expect((await axe(failed.container)).violations).toEqual([]);
  });
});
