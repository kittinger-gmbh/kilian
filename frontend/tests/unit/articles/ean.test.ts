import { describe, expect, it } from "vitest";
import {
  formatForDisplay,
  isCustom,
  normalise,
  validate,
} from "../../../src/sections/articles/ean";

// Shared vectors (the same as in backend/tests/Kilian.Api.UnitTests/Articles/EanTests.cs):
// - spaces and hyphens removed: "4006-3813 33931" → "4006381333931"
// - non-digits → invalidFormat: "40063813339A1"
// - lengths other than 8, 12, 13 → invalidLength: "12345", "1234567"
// - wrong check digit → invalidCheckDigit: "4006381333932"
// - valid: "4006381333931" (EAN-13), "96385074" (EAN-8)
// - valid 12-digit UPC-A "036000291452" → normalised "0036000291452"
// - isCustom: true exactly for 13 digits starting "2100000"

describe("normalise", () => {
  it("removes spaces and hyphens", () => {
    expect(normalise("4006-3813 33931")).toBe("4006381333931");
  });

  it("keeps an EAN-13 and an EAN-8 as they are", () => {
    expect(normalise("4006381333931")).toBe("4006381333931");
    expect(normalise("96385074")).toBe("96385074");
  });

  it("pads a 12-digit UPC-A to 13 digits with a leading zero", () => {
    expect(normalise("036000291452")).toBe("0036000291452");
  });
});

describe("validate", () => {
  it("accepts a valid EAN-13", () => {
    expect(validate("4006381333931")).toBe("valid");
  });

  it("accepts a valid EAN-8", () => {
    expect(validate("96385074")).toBe("valid");
  });

  it("accepts a valid UPC-A", () => {
    expect(validate("036000291452")).toBe("valid");
  });

  it("accepts an EAN typed with spaces and hyphens", () => {
    expect(validate("4006-3813 33931")).toBe("valid");
  });

  it("refuses a wrong check digit", () => {
    expect(validate("4006381333932")).toBe("invalidCheckDigit");
  });

  it("refuses a length other than 8, 12 or 13", () => {
    expect(validate("12345")).toBe("invalidLength");
    expect(validate("1234567")).toBe("invalidLength");
  });

  it("refuses anything but digits", () => {
    expect(validate("40063813339A1")).toBe("invalidFormat");
  });
});

describe("isCustom", () => {
  it("is true for 13 digits starting 2100000", () => {
    expect(isCustom("2100000000000")).toBe(true);
    expect(isCustom("2100000999990")).toBe(true);
  });

  it("is false for other 13-digit EANs", () => {
    expect(isCustom("4006381333931")).toBe(false);
    expect(isCustom("2100001000000")).toBe(false);
  });

  it("is false for other lengths", () => {
    expect(isCustom("210000012")).toBe(false);
    expect(isCustom("96385074")).toBe(false);
  });
});

describe("formatForDisplay", () => {
  it("groups an EAN-13 as 1, 6 and 6 digits", () => {
    expect(formatForDisplay("4006381333931")).toBe("4 006381 333931");
  });

  it("groups an EAN-8 as 4 and 4 digits", () => {
    expect(formatForDisplay("96385074")).toBe("9638 5074");
  });
});
