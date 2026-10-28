import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { HistorySection, type HistoryEntry } from "../../../src/components/HistoryList";
import { vendorHistoryFormat } from "../../../src/sections/admin/vendors/vendorHistory";

// Contract: `HistorySection` (components/HistoryList.tsx, here with the vendor field labels) renders
// an h2 `common.history.title` and an <ol> with one <li> per entry, newest first. Each <li> has a
// header line "date, time · event von name" followed by one line per changed field. The history is
// loaded as soon as the section is mounted; a failure shows `common.history.loadFailed` and a retry
// button; when `refreshKey` changes it is loaded again. The edit dialog has no history any more.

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

describe("HistorySection (vendor history, US5)", () => {
  it("is expanded, loads at once and lists one entry per action with one line per changed field", async () => {
    const loadHistory = vi.fn().mockResolvedValue(entries);
    render(<HistorySection {...vendorHistoryFormat} loadHistory={loadHistory} />);

    expect(screen.getByRole("heading", { level: 2, name: t("common.history.title") })).toBeTruthy();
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
    render(<HistorySection {...vendorHistoryFormat} loadHistory={loadHistory} />);

    expect(await screen.findByText(t("common.history.loadFailed"))).toBeTruthy();
    expect(screen.queryByRole("listitem")).toBeNull();

    await userEvent.click(screen.getByRole("button", { name: t("error.retry") }));
    await waitFor(() => expect(screen.getAllByRole("listitem")).toHaveLength(4));
    expect(screen.queryByText(t("common.history.loadFailed"))).toBeNull();
    expect(loadHistory).toHaveBeenCalledTimes(2);
  });

  it("reloads when refreshKey changes", async () => {
    const loadHistory = vi.fn().mockResolvedValue(entries);
    const { rerender } = render(
      <HistorySection {...vendorHistoryFormat} loadHistory={loadHistory} refreshKey="a" />,
    );
    await screen.findAllByRole("listitem");
    rerender(<HistorySection {...vendorHistoryFormat} loadHistory={loadHistory} refreshKey="b" />);
    await waitFor(() => expect(loadHistory).toHaveBeenCalledTimes(2));
  });

  it("shows a cascaded entry's causedBy as a text line, not a link", async () => {
    const cascaded: HistoryEntry[] = [
      {
        id: 9,
        event: "Deactivated",
        occurredAt: at(9, 8, 30),
        by: "Max Beispiel",
        causedBy: { id: "c1", displayName: "Weihnachten" },
        changes: [{ field: "isActive", old: true, new: false }],
      },
    ];
    render(
      <HistorySection {...vendorHistoryFormat} loadHistory={vi.fn().mockResolvedValue(cascaded)} />,
    );
    const row = await screen.findByRole("listitem");
    expect(text(row)).toContain("Ausgelöst durch: Weihnachten");
    expect(row.querySelector("a")).toBeNull();
  });

  it("has no axe violations loaded and after a failure", async () => {
    const { container, unmount } = render(
      <HistorySection {...vendorHistoryFormat} loadHistory={vi.fn().mockResolvedValue(entries)} />,
    );
    await screen.findAllByRole("listitem");
    expect((await axe(container)).violations).toEqual([]);
    unmount();
    const failed = render(
      <HistorySection
        {...vendorHistoryFormat}
        loadHistory={vi.fn().mockRejectedValue(new TypeError("x"))}
      />,
    );
    await screen.findByText(t("common.history.loadFailed"));
    expect((await axe(failed.container)).violations).toEqual([]);
  });
});
