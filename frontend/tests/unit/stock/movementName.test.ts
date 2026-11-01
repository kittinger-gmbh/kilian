import { describe, expect, it } from "vitest";
import { movementHistoryFormat } from "../../../src/sections/stock/movementHistory";
import { movementName } from "../../../src/sections/stock/movementName";

const created = new Date(2026, 10, 1, 14, 32).toISOString();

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
});
