// Red until T099 (frontend/src/sections/pos/DenominationCount.tsx) exists: the grid is a stub that renders nothing.
// Contract: ui-routes.md "Day closing" (denomination rows, integers, running total), design-guidelines 3p "Denomination grid".
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { DenominationCount } from "../../../src/sections/pos/DenominationCount";
import type { DenominationCounts } from "../../../src/sections/pos/denominations";
import { eur, setLayout } from "./posTestUtils";

/** The row labels, largest first (the closing screen's denomination grid). */
const LABELS = [
  "500 €",
  "200 €",
  "100 €",
  "50 €",
  "20 €",
  "10 €",
  "5 €",
  "2 €",
  "1 €",
  "50 Cent",
  "20 Cent",
  "10 Cent",
  "5 Cent",
  "2 Cent",
  "1 Cent",
];

/** A controlled grid: the counts live in state, as on the closing screen. */
function Harness({ onChange }: { onChange?: (counts: DenominationCounts) => void }) {
  const [counts, setCounts] = useState<DenominationCounts>({});
  return (
    <main>
      <DenominationCount
        counts={counts}
        onChange={(next) => {
          setCounts(next);
          onChange?.(next);
        }}
      />
    </main>
  );
}

const countField = (label: string) => screen.getByRole("textbox", { name: label });

beforeEach(() => {
  setLayout(false);
});

describe("DenominationCount rows", () => {
  it("shows one count field per denomination, largest first", () => {
    render(<Harness />);
    const fields = screen.getAllByRole("textbox");
    expect(fields).toHaveLength(LABELS.length);
    for (const label of LABELS) {
      expect(countField(label)).toBeTruthy();
    }
    for (let index = 1; index < LABELS.length; index++) {
      const previous = countField(LABELS[index - 1]!);
      const current = countField(LABELS[index]!);
      expect(
        previous.compareDocumentPosition(current) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
    }
  });

  it("shows the subtotal of a row as its count times the value", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.type(countField("500 €"), "2");
    expect(document.body.textContent).toContain(eur(1000));
  });

  it("reports the counts as whole numbers from 0 only", async () => {
    const user = userEvent.setup();
    const seen: DenominationCounts[] = [];
    render(<Harness onChange={(counts) => seen.push(counts)} />);
    await user.type(countField("10 €"), "-1,5");
    await user.type(countField("2 Cent"), "7");

    expect(seen.length).toBeGreaterThan(0);
    for (const counts of seen) {
      for (const value of Object.values(counts)) {
        expect(Number.isInteger(value)).toBe(true);
        expect(value).toBeGreaterThanOrEqual(0);
      }
    }
    expect((countField("10 €") as HTMLInputElement).value).not.toMatch(/[-,]/);
  });

  it("reports the typed count of the row that changed", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    await user.type(countField("5 €"), "3");
    expect(onChange).toHaveBeenLastCalledWith({ n5: 3 });
  });

  it("is accessible", async () => {
    render(<Harness />);
    expect(screen.getAllByRole("textbox")).toHaveLength(LABELS.length);
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("DenominationCount touch targets", () => {
  it("marks the count fields and the +/- steps as primary touch targets (56 px, FR-045)", () => {
    render(<Harness />);
    for (const label of LABELS) {
      expect(countField(label).getAttribute("data-touch"), label).toBe("primary");
    }
    const steps = within(
      screen.getByRole("group", { name: t("pos.closing.denomination") }),
    ).getAllByRole("button");
    expect(steps).toHaveLength(LABELS.length * 2);
    for (const step of steps) {
      expect(step.getAttribute("data-touch")).toBe("primary");
    }
  });
});
