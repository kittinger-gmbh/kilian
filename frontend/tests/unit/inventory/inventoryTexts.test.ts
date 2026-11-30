import { describe, expect, it } from "vitest";
import type { InventoryRun } from "../../../src/sections/inventory/types";
import { runName, statusLabel } from "../../../src/sections/inventory/inventoryTexts";

const run: Pick<InventoryRun, "location" | "inventoryDate"> = {
  location: { id: "s1", name: "Laden", isActive: true },
  inventoryDate: "2026-12-31",
};

describe("inventory texts", () => {
  it("names a run by location and Stichtag", () => {
    expect(runName(run)).toBe("Inventur Laden zum 31.12.2026");
  });

  it("keeps the Stichtag day regardless of the browser time zone", () => {
    expect(runName({ ...run, inventoryDate: "2027-01-01" })).toBe("Inventur Laden zum 01.01.2027");
  });

  it.each([
    ["open", "Offen"],
    ["closed", "Geschlossen"],
    ["booked", "Ausgebucht"],
  ] as const)("labels the status %s", (status, label) => {
    expect(statusLabel(status)).toBe(label);
  });
});
