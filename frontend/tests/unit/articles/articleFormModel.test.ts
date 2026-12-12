import { describe, expect, it } from "vitest";
import {
  EMPTY,
  parsePrice,
  returnPathOf,
  validateArticleForm,
} from "../../../src/sections/articles/articleFormModel";

describe("articleFormModel", () => {
  it("accepts only return paths inside the movement pages", () => {
    expect(returnPathOf("/start/lagerbewegungen/abc")).toBe("/start/lagerbewegungen/abc");
    expect(returnPathOf("/start/lagerbewegungen/../x")).toBeNull();
    expect(returnPathOf("//evil.example")).toBeNull();
    expect(returnPathOf(null)).toBeNull();
  });

  it("reports the required fields and builds no input", () => {
    const prices = { hasVendor: false, buying: parsePrice(""), selling: parsePrice("") };
    const { errors, input } = validateArticleForm(EMPTY, prices);
    expect(input).toBeUndefined();
    expect(errors).toEqual({
      vendor: "articles.error.vendor.required",
      category: "articles.error.category.required",
      name: "articles.error.name.required",
    });
  });

  it("builds the input with the first EAN as main when the main EAN is not in the list", () => {
    const values = {
      ...EMPTY,
      vendorId: "v",
      categoryId: "c",
      name: " Schraube ",
      eans: ["4006381333931"],
      mainEan: "other",
    };
    const prices = { hasVendor: true, buying: parsePrice("1,00"), selling: parsePrice("2,00") };
    const { errors, input } = validateArticleForm(values, prices);
    expect(errors).toEqual({});
    expect(input).toMatchObject({
      name: "Schraube",
      manufacturerNumber: null,
      buyingPrice: 1,
      sellingPrice: 2,
      valuation: null,
      mainEan: "4006381333931",
    });
  });
});
