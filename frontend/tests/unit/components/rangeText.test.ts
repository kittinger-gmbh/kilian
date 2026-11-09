import { describe, expect, it } from "vitest";
import { orderedRange } from "../../../src/components/rangeText";

describe("orderedRange", () => {
  it("swaps the texts of a reversed range, keeping what was typed", () => {
    expect(orderedRange("20,5", "5")).toEqual(["5", "20,5"]);
    expect(orderedRange("2", "-3")).toEqual(["-3", "2"]);
  });

  it("leaves a correct, partial, empty or unusable range alone", () => {
    expect(orderedRange("5", "20")).toEqual(["5", "20"]);
    expect(orderedRange("5", "5")).toEqual(["5", "5"]);
    expect(orderedRange("5", "")).toEqual(["5", ""]);
    expect(orderedRange("", "")).toEqual(["", ""]);
    expect(orderedRange("abc", "1")).toEqual(["abc", "1"]);
  });
});
