import { describe, expect, it } from "vitest";
import {
  changeCriteria,
  parseEvaluationCriteria,
  resetFilters,
  toApiParams,
  toSearchParams,
  type EvaluationCriteria,
} from "../../../src/sections/inventory/evaluationQuery";

const vendorId = "0190b1c2-3d4e-7f60-8a1b-2c3d4e5f6a7b";

describe("evaluation criteria in the address", () => {
  it("round trips every evaluation key", () => {
    const criteria: EvaluationCriteria = {
      view: "differences",
      article: "Kerze",
      vendorId,
      valueBasis: "buyingPrice",
      stockFrom: -2,
      stockTo: 10.5,
      countedFrom: 0,
      countedTo: 4,
      differenceFrom: -3.25,
      differenceTo: 1,
      page: 3,
    };
    const params = toSearchParams(criteria);
    expect(params.get("view")).toBe("differences");
    expect(params.get("article")).toBe("Kerze");
    expect(params.get("vendorId")).toBe(vendorId);
    expect(params.get("valueBasis")).toBe("buyingPrice");
    expect(params.get("stockFrom")).toBe("-2");
    expect(params.get("stockTo")).toBe("10.5");
    expect(params.get("countedFrom")).toBe("0");
    expect(params.get("countedTo")).toBe("4");
    expect(params.get("differenceFrom")).toBe("-3.25");
    expect(params.get("differenceTo")).toBe("1");
    expect(params.get("page")).toBe("3");
    expect(parseEvaluationCriteria(params)).toEqual(criteria);
  });

  it("omits the default view, empty criteria and the first page", () => {
    const params = toSearchParams({ view: "all", article: "", page: 1 });
    expect([...params.keys()]).toEqual([]);
  });

  it("reads an absent view as all and an absent page as page 1", () => {
    expect(parseEvaluationCriteria(new URLSearchParams())).toEqual({ view: "all", page: 1 });
  });

  it("drops unknown keys", () => {
    expect(parseEvaluationCriteria(new URLSearchParams("foo=bar&article=Kerze"))).toEqual({
      view: "all",
      article: "Kerze",
      page: 1,
    });
  });

  it("drops invalid values silently", () => {
    const params = new URLSearchParams({
      view: "fehlend",
      vendorId: "nicht-eine-id",
      valueBasis: "ek",
      stockFrom: "abc",
      countedFrom: "1,5",
      differenceFrom: "1.2345",
      page: "0",
    });
    expect(parseEvaluationCriteria(params)).toEqual({ view: "all", page: 1 });
  });

  it("accepts the views differences and missing", () => {
    expect(parseEvaluationCriteria(new URLSearchParams("view=missing")).view).toBe("missing");
    expect(parseEvaluationCriteria(new URLSearchParams("view=differences")).view).toBe(
      "differences",
    );
  });

  it("accepts negative quantities for the stock and difference ranges", () => {
    const criteria = parseEvaluationCriteria(
      new URLSearchParams("differenceFrom=-5&differenceTo=-1"),
    );
    expect(criteria.differenceFrom).toBe(-5);
    expect(criteria.differenceTo).toBe(-1);
  });

  it("swaps the bounds of a reversed range, so the filter still works", () => {
    const criteria = parseEvaluationCriteria(
      new URLSearchParams("stockFrom=30&stockTo=10&countedFrom=1&differenceFrom=2&differenceTo=-3"),
    );
    expect(criteria.stockFrom).toBe(10);
    expect(criteria.stockTo).toBe(30);
    expect(criteria.countedFrom).toBe(1);
    expect(criteria.differenceFrom).toBe(-3);
    expect(criteria.differenceTo).toBe(2);
  });

  it("drops a page that is not a whole number", () => {
    expect(parseEvaluationCriteria(new URLSearchParams("page=2.5")).page).toBe(1);
  });
});

describe("mapping to the API parameters", () => {
  it("always sends the view and the page", () => {
    const params = toApiParams({ view: "all", page: 1 });
    expect(Object.fromEntries(params)).toEqual({ view: "all", page: "1" });
  });

  it("maps the criteria to the names of the evaluation endpoint", () => {
    const params = toApiParams({
      view: "missing",
      article: "Kerze",
      vendorId,
      valueBasis: "valuation",
      stockFrom: 1,
      stockTo: 2.5,
      countedFrom: 0,
      countedTo: 0,
      differenceFrom: -4,
      differenceTo: -1,
      page: 2,
    });
    expect(Object.fromEntries(params)).toEqual({
      view: "missing",
      article: "Kerze",
      vendorId,
      valueBasis: "valuation",
      stockFrom: "1",
      stockTo: "2.5",
      countedFrom: "0",
      countedTo: "0",
      differenceFrom: "-4",
      differenceTo: "-1",
      page: "2",
    });
  });
});

describe("changes of criteria", () => {
  it("resets the page when a criterion changes", () => {
    expect(changeCriteria({ view: "all", article: "a", page: 4 }, { article: "b" })).toEqual({
      view: "all",
      article: "b",
      page: 1,
    });
  });

  it("keeps the other criteria", () => {
    expect(changeCriteria({ view: "all", vendorId, page: 4 }, { view: "differences" })).toEqual({
      view: "differences",
      vendorId,
      page: 1,
    });
  });

  it("clears a criterion when it is set to undefined", () => {
    const next = changeCriteria({ view: "all", vendorId, page: 1 }, { vendorId: undefined });
    expect(toSearchParams(next).has("vendorId")).toBe(false);
  });

  it("resets the filters but keeps the view", () => {
    expect(
      resetFilters({
        view: "differences",
        article: "Kerze",
        vendorId,
        stockFrom: 2,
        page: 5,
      }),
    ).toEqual({ view: "differences", page: 1 });
  });
});

describe("sort in the address (feature 008)", () => {
  it("reads sort and dir for every sortable column", () => {
    for (const key of ["article", "vendor", "value", "stock", "counted", "difference"]) {
      expect(parseEvaluationCriteria(new URLSearchParams(`sort=${key}&dir=desc`)).sort).toEqual({
        key,
        dir: "desc",
      });
    }
    expect(parseEvaluationCriteria(new URLSearchParams("sort=stock")).sort).toEqual({
      key: "stock",
      dir: "asc",
    });
  });

  it("drops an unknown column or direction and a direction alone", () => {
    expect(parseEvaluationCriteria(new URLSearchParams("sort=name")).sort).toBeUndefined();
    expect(parseEvaluationCriteria(new URLSearchParams("sort=stock&dir=up")).sort).toBeUndefined();
    expect(parseEvaluationCriteria(new URLSearchParams("dir=desc")).sort).toBeUndefined();
  });

  it("writes sort and dir to the address and to the API query only with a sort", () => {
    const sorted: EvaluationCriteria = {
      view: "all",
      sort: { key: "difference", dir: "asc" },
      page: 1,
    };
    expect(toSearchParams(sorted).get("sort")).toBe("difference");
    expect(toSearchParams(sorted).get("dir")).toBe("asc");
    expect(toApiParams(sorted).get("sort")).toBe("difference");
    expect(toSearchParams({ view: "all", page: 1 }).has("sort")).toBe(false);
    expect(toApiParams({ view: "all", page: 1 }).has("dir")).toBe(false);
  });

  it("keeps the sort when a filter or the view changes, and starts again on page 1", () => {
    const current: EvaluationCriteria = {
      view: "all",
      page: 3,
      sort: { key: "counted", dir: "desc" },
    };
    expect(changeCriteria(current, { view: "missing" })).toEqual({
      view: "missing",
      page: 1,
      sort: { key: "counted", dir: "desc" },
    });
    expect(changeCriteria(current, { sort: undefined }).sort).toBeUndefined();
  });

  it("keeps the view and the sort when the filters are reset", () => {
    const current: EvaluationCriteria = {
      view: "differences",
      article: "Kerze",
      page: 2,
      sort: { key: "value", dir: "asc" },
    };
    expect(resetFilters(current)).toEqual({
      view: "differences",
      page: 1,
      sort: { key: "value", dir: "asc" },
    });
  });
});
