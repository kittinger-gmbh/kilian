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

  it("swaps the prices when the range is reversed, so the filter still works", () => {
    const criteria = parseCriteria(new URLSearchParams("sellingPriceFrom=30&sellingPriceTo=10"));
    expect(criteria.sellingPriceFrom).toBe(10);
    expect(criteria.sellingPriceTo).toBe(30);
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

describe("sort in the address (feature 008)", () => {
  it("reads sort and dir, defaulting the direction to ascending", () => {
    expect(parseCriteria(new URLSearchParams("sort=sellingPrice&dir=desc")).sort).toEqual({
      key: "sellingPrice",
      dir: "desc",
    });
    expect(parseCriteria(new URLSearchParams("sort=stock")).sort).toEqual({
      key: "stock",
      dir: "asc",
    });
  });

  it("drops an unknown column or direction and a direction alone", () => {
    expect(parseCriteria(new URLSearchParams("sort=buyingPrice")).sort).toBeUndefined();
    expect(parseCriteria(new URLSearchParams("sort=name&dir=up")).sort).toBeUndefined();
    expect(parseCriteria(new URLSearchParams("dir=desc")).sort).toBeUndefined();
  });

  it("writes sort and dir to the address and to the API query only with a sort", () => {
    const sorted: ArticleCriteria = { sort: { key: "vendor", dir: "desc" }, page: 1 };
    expect(toSearchParams(sorted).toString()).toBe("sort=vendor&dir=desc");
    expect(toApiParams(sorted).get("sort")).toBe("vendor");
    expect(toApiParams(sorted).get("dir")).toBe("desc");
    expect(toSearchParams({ page: 1 }).has("sort")).toBe(false);
    expect(toApiParams({ page: 1 }).has("dir")).toBe(false);
  });

  it("keeps the sort and the filters when the sort changes, and starts again on page 1", () => {
    const current: ArticleCriteria = { vendorId, page: 4, sort: { key: "name", dir: "asc" } };
    expect(changeCriteria(current, { sort: { key: "stock", dir: "asc" } })).toEqual({
      vendorId,
      page: 1,
      sort: { key: "stock", dir: "asc" },
    });
    expect(changeCriteria(current, { sort: undefined }).sort).toBeUndefined();
  });

  it("keeps the sort when a filter changes", () => {
    const current: ArticleCriteria = { page: 2, sort: { key: "category", dir: "desc" } };
    expect(changeCriteria(current, { vendorId })).toEqual({
      vendorId,
      page: 1,
      sort: { key: "category", dir: "desc" },
    });
  });
});
