import { describe, expect, it } from "vitest";
import type { components } from "../../../src/api/schema";
import { movementHistoryFormat } from "../../../src/sections/stock/movementHistory";
import { movementName, movementRefName } from "../../../src/sections/stock/movementName";
import { movementTitle } from "../../../src/sections/stock/MovementDetailsPage";

type MovementRef = components["schemas"]["MovementRef"];
type StockMovement = components["schemas"]["StockMovement"];

const created = new Date(2026, 10, 1, 14, 32).toISOString();
const effective = new Date(2026, 11, 31, 23, 59).toISOString();

describe("movement names", () => {
  it("names a movement by type and creation time", () => {
    expect(movementName("delivery", created)).toBe("Lieferung vom 01.11.2026, 14:32");
    expect(movementName("transfer", created)).toBe("Umlagerung vom 01.11.2026, 14:32");
    expect(movementName("correction", created)).toBe("Korrektur vom 01.11.2026, 14:32");
  });

  it("shows the reverted movement of a history entry by type and creation time", () => {
    const value = { id: "m1", type: "delivery", createdAt: created };
    expect(movementHistoryFormat.formatValue!("reverts", value)).toBe(
      "Lieferung vom 01.11.2026, 14:32",
    );
  });

  it("names a movement ref by creation time when it is no inventory booking", () => {
    const ref: MovementRef = {
      id: "m1",
      type: "delivery",
      status: "finalized",
      createdAt: created,
      effectiveAt: created,
      inventoryRun: null,
    };
    expect(movementRefName(ref)).toBe("Lieferung vom 01.11.2026, 14:32");
  });

  it("names an inventory booking by its effective time", () => {
    const ref: MovementRef = {
      id: "m2",
      type: "correction",
      status: "finalized",
      createdAt: created,
      effectiveAt: effective,
      inventoryRun: {
        id: "0195f6a0-0000-7000-8000-000000000010",
        location: { id: "s1", name: "Laden", isActive: true },
        inventoryDate: "2026-12-31",
      },
    };
    expect(movementRefName(ref)).toBe("Korrektur vom 31.12.2026, 23:59");
  });

  it("titles the details page of an inventory booking by its effective time", () => {
    const booking: StockMovement = {
      id: "m2",
      type: "correction",
      status: "finalized",
      registerTransaction: null,
      reason: null,
      lines: [],
      created: { at: created, by: "Test Person" },
      lastChanged: { at: created, by: "Test Person" },
      finalized: { at: created, by: "Test Person" },
      effectiveAt: effective,
      inventoryRun: {
        id: "0195f6a0-0000-7000-8000-000000000010",
        location: { id: "s1", name: "Laden", isActive: true },
        inventoryDate: "2026-12-31",
      },
      etag: '"m2-1"',
    };
    expect(movementTitle(booking)).toBe("Korrektur vom 31.12.2026, 23:59");
  });

  it("titles the details page of other movements by their creation time", () => {
    const correction: StockMovement = {
      id: "m3",
      type: "correction",
      status: "finalized",
      registerTransaction: null,
      reason: null,
      lines: [],
      created: { at: created, by: "Test Person" },
      lastChanged: { at: created, by: "Test Person" },
      effectiveAt: effective,
      inventoryRun: null,
      etag: '"m3-1"',
    };
    expect(movementTitle(correction)).toBe("Korrektur vom 01.11.2026, 14:32");
  });
});
