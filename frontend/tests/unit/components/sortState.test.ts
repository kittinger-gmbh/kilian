import { describe, expect, it } from "vitest";
import { nextSort, readSort, writeSort } from "../../../src/components/sortState";

type Key = "name" | "price";
const KEYS: readonly Key[] = ["name", "price"];

describe("nextSort", () => {
  it("starts a column ascending", () => {
    expect(nextSort<Key>(undefined, "name")).toEqual({ key: "name", dir: "asc" });
  });

  it("turns ascending into descending and descending into off", () => {
    expect(nextSort<Key>({ key: "name", dir: "asc" }, "name")).toEqual({
      key: "name",
      dir: "desc",
    });
    expect(nextSort<Key>({ key: "name", dir: "desc" }, "name")).toBeUndefined();
  });

  it("starts another column ascending", () => {
    expect(nextSort<Key>({ key: "name", dir: "desc" }, "price")).toEqual({
      key: "price",
      dir: "asc",
    });
  });
});

describe("readSort", () => {
  it("reads sort and dir", () => {
    expect(readSort(new URLSearchParams("sort=price&dir=desc"), KEYS)).toEqual({
      key: "price",
      dir: "desc",
    });
  });

  it("defaults the direction to ascending", () => {
    expect(readSort(new URLSearchParams("sort=name"), KEYS)).toEqual({ key: "name", dir: "asc" });
  });

  it("drops an unknown column, an unknown direction and a direction alone", () => {
    expect(readSort(new URLSearchParams("sort=nope&dir=asc"), KEYS)).toBeUndefined();
    expect(readSort(new URLSearchParams("sort=name&dir=up"), KEYS)).toBeUndefined();
    expect(readSort(new URLSearchParams("dir=desc"), KEYS)).toBeUndefined();
  });
});

describe("writeSort", () => {
  it("writes both parameters only with a sort", () => {
    const params = new URLSearchParams();
    writeSort(params, { key: "price", dir: "desc" });
    expect(params.toString()).toBe("sort=price&dir=desc");
    const empty = new URLSearchParams();
    writeSort(empty, undefined);
    expect(empty.toString()).toBe("");
  });
});
