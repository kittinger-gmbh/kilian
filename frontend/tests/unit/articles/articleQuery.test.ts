import { describe, expect, it } from "vitest";
import {
  changeCriteria,
  parseCriteria,
  toApiParams,
  toSearchParams,
  type ArticleCriteria,
} from "../../../src/sections/articles/articleQuery";

const vendorId = "0190b1c2-3d4e-7f60-8a1b-2c3d4e5f6a7b";
const categoryId = "0190b1c2-3d4e-7f60-8a1b-2c3d4e5f6a7c";

describe("criteria in the address", () => {
  it("round trips every list key", () => {
    const criteria: ArticleCriteria = {
      q: "Kerze",
      name: "Stumpen rot",
      vendorId,
      categoryId,
      sellingPriceFrom: 9.9,
      sellingPriceTo: 25,
      inactive: true,
      page: 3,
    };
    const params = toSearchParams(criteria);
    expect(params.get("q")).toBe("Kerze");
    expect(params.get("name")).toBe("Stumpen rot");
    expect(params.get("vendorId")).toBe(vendorId);
    expect(params.get("categoryId")).toBe(categoryId);
    expect(params.get("sellingPriceFrom")).toBe("9.9");
    expect(params.get("sellingPriceTo")).toBe("25");
    expect(params.get("inactive")).toBe("1");
    expect(params.get("page")).toBe("3");
    expect(parseCriteria(params)).toEqual(criteria);
  });

  it("omits empty criteria and the first page", () => {
    const params = toSearchParams({ q: "", inactive: false, page: 1 });
    expect([...params.keys()]).toEqual([]);
  });

  it("reads an absent page as page 1", () => {
    expect(parseCriteria(new URLSearchParams("q=Kerze")).page).toBe(1);
  });

  it("drops unknown keys", () => {
    expect(parseCriteria(new URLSearchParams("foo=bar&q=Kerze"))).toEqual({ q: "Kerze", page: 1 });
  });

  it("drops invalid values silently", () => {
    const params = new URLSearchParams({
      vendorId: "nicht-eine-id",
      categoryId: "12",
      sellingPriceFrom: "abc",
      sellingPriceTo: "9,90",
      page: "0",
      inactive: "0",
    });
    expect(parseCriteria(params)).toEqual({ page: 1 });
  });

  it("drops prices with more than two decimals", () => {
    expect(
      parseCriteria(new URLSearchParams("sellingPriceFrom=3.985")).sellingPriceFrom,
    ).toBeUndefined();
  });

  it("drops both prices when the range is reversed", () => {
    const criteria = parseCriteria(new URLSearchParams("sellingPriceFrom=30&sellingPriceTo=10"));
    expect(criteria.sellingPriceFrom).toBeUndefined();
    expect(criteria.sellingPriceTo).toBeUndefined();
  });

  it("drops a page that is not a whole number", () => {
    expect(parseCriteria(new URLSearchParams("page=2.5")).page).toBe(1);
  });
});

describe("mapping to the API parameters", () => {
  it("sends the active articles unless the switch is on", () => {
    expect(toApiParams({ page: 1 }).get("status")).toBe("active");
    expect(toApiParams({ page: 1, inactive: false }).get("status")).toBe("active");
  });

  it("sends all articles when the switch is on", () => {
    expect(toApiParams({ page: 1, inactive: true }).get("status")).toBe("all");
  });

  it("maps the criteria to the names of the list endpoint", () => {
    const params = toApiParams({
      q: "Kerze",
      name: "rot",
      vendorId,
      categoryId,
      sellingPriceFrom: 1,
      sellingPriceTo: 2.5,
      page: 2,
    });
    expect(Object.fromEntries(params)).toEqual({
      q: "Kerze",
      name: "rot",
      vendorId,
      categoryId,
      sellingPriceFrom: "1",
      sellingPriceTo: "2.5",
      status: "active",
      page: "2",
    });
  });
});

describe("changeCriteria", () => {
  it("resets the page when a criterion changes", () => {
    expect(changeCriteria({ q: "a", page: 4 }, { q: "b" })).toEqual({ q: "b", page: 1 });
  });

  it("keeps the other criteria", () => {
    expect(changeCriteria({ q: "a", vendorId, page: 4 }, { q: "b" })).toEqual({
      q: "b",
      vendorId,
      page: 1,
    });
  });
});
