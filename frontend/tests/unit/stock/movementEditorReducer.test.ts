import { describe, expect, it } from "vitest";
import {
  emptyState,
  newLine,
  type EditorLine,
  type EditorState,
} from "../../../src/sections/stock/movementDocument";
import {
  movementEditorReducer,
  typeField,
  type MovementEditorAction,
} from "../../../src/sections/stock/movementEditorReducer";

const ARTICLE = { id: "a1", name: "Kerze", isActive: true, mainEan: null };

function line(overrides: Partial<EditorLine> = {}): EditorLine {
  return { ...newLine(ARTICLE), id: "l1", ...overrides };
}

function run(state: EditorState, action: MovementEditorAction): EditorState {
  return movementEditorReducer(state, action);
}

describe("movementEditorReducer", () => {
  it("patches the header and leaves the lines", () => {
    const state = { ...emptyState("delivery"), lines: [line()] };
    const next = run(state, { type: "patchHeader", patch: { vendorId: "v1" } });
    expect(next.vendorId).toBe("v1");
    expect(next.lines).toBe(state.lines);
  });

  it("adds a line at the end and removes it by id", () => {
    const first = line({ id: "l1" });
    const second = line({ id: "l2" });
    const added = run(
      { ...emptyState("delivery"), lines: [first] },
      { type: "addLine", line: second },
    );
    expect(added.lines.map((l) => l.id)).toEqual(["l1", "l2"]);
    expect(run(added, { type: "removeLine", lineId: "l1" }).lines.map((l) => l.id)).toEqual(["l2"]);
  });

  it("sets a delivery count per location and leaves other lines", () => {
    const state = { ...emptyState("delivery"), lines: [line({ id: "l1" }), line({ id: "l2" })] };
    const next = run(state, { type: "setCell", lineId: "l1", column: "loc1", text: "3" });
    expect(next.lines[0]!.counts).toEqual({ loc1: "3" });
    expect(next.lines[1]!).toBe(state.lines[1]!);
  });

  it("sets a transfer quantity", () => {
    const state = { ...emptyState("transfer"), lines: [line()] };
    expect(
      run(state, { type: "setCell", lineId: "l1", column: "quantity", text: "4" }).lines[0]!
        .quantity,
    ).toBe("4");
  });

  it("keeps a correction's change and new count in step", () => {
    const base = line({ available: 10 });
    const byCount = typeField("correction", base, "newCount", "12");
    expect(byCount).toMatchObject({ quantity: "+2", enteredAs: "newCount", baseStock: 10 });
    const byChange = typeField("correction", base, "quantity", "−3");
    expect(byChange).toMatchObject({ newCount: "7", enteredAs: "change", baseStock: 10 });
    expect(typeField("correction", line(), "newCount", "5").quantity).toBe("");
    expect(typeField("correction", line(), "quantity", "+1").newCount).toBe("");
  });

  it("adds a location in the order of the location list, unknown ones behind", () => {
    const state = { ...emptyState("delivery"), locationIds: ["b", "x"] };
    const next = run(state, { type: "addLocation", locationId: "a", order: ["a", "b", "c"] });
    expect(next.locationIds).toEqual(["a", "b", "x"]);
  });

  it("removes a location and its counts", () => {
    const state = {
      ...emptyState("delivery"),
      locationIds: ["a", "b"],
      lines: [line({ counts: { a: "1", b: "2" } })],
    };
    const next = run(state, { type: "removeLocation", locationId: "a" });
    expect(next.locationIds).toEqual(["b"]);
    expect(next.lines[0]!.counts).toEqual({ b: "2" });
  });

  it("merges the reported stock and returns the same state for an empty report", () => {
    const state = { ...emptyState("transfer"), lines: [line({ id: "l1" }), line({ id: "l2" })] };
    const next = run(state, {
      type: "mergeAvailable",
      available: new Map<string, number | null>([["l1", 5]]),
    });
    expect(next.lines[0]!.available).toBe(5);
    expect(next.lines[1]!).toBe(state.lines[1]!);
    expect(run(state, { type: "mergeAvailable", available: new Map() })).toBe(state);
  });

  it("recalculates correction lines from the current stock", () => {
    const counted = line({ id: "l1", enteredAs: "newCount", newCount: "8", available: 10 });
    const changed = line({ id: "l2", enteredAs: "change", quantity: "+2", available: 10 });
    const untouched = line({ id: "l3", quantity: "+1", available: 10 });
    const state = { ...emptyState("correction"), lines: [counted, changed, untouched] };
    const next = run(state, {
      type: "recalculate",
      stock: new Map([
        ["l1", 6],
        ["l2", 6],
      ]),
    });
    expect(next.lines[0]!).toMatchObject({ available: 6, newCount: "8", quantity: "+2" });
    expect(next.lines[1]!).toMatchObject({ available: 6, quantity: "+2", newCount: "8" });
    expect(next.lines[2]!).toBe(untouched);
  });

  it("does not recalculate a line whose article was deleted", () => {
    const gone = line({ id: "l1", article: null });
    const state = { ...emptyState("correction"), lines: [gone] };
    expect(run(state, { type: "recalculate", stock: new Map([["l1", 6]]) }).lines[0]!).toBe(gone);
  });

  it("releases with a new state value of the same content", () => {
    const state = { ...emptyState("delivery"), lines: [line()] };
    const next = run(state, { type: "release" });
    expect(next).not.toBe(state);
    expect(next).toEqual(state);
  });
});
