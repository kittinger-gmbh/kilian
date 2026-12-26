import { describe, expect, it } from "vitest";
import {
  formatAccountLabel,
  isValidAccountNumber,
  parseAccountNumber,
} from "../../../src/sections/admin/proceedsAccounts/accountNumber";

describe("accountNumber", () => {
  it.each(["3000", "3999", "4000", "4020", "4999"])("accepts %j", (text) => {
    expect(isValidAccountNumber(text)).toBe(true);
    expect(parseAccountNumber(text)).toBe(Number(text));
  });

  it.each([
    "4 020",
    "+4020",
    "400",
    "40200",
    "1999",
    "5000",
    "abc",
    "",
    "4020.5",
    "4020,0",
    "-4020",
  ])("rejects %j", (text) => {
    expect(isValidAccountNumber(text)).toBe(false);
    expect(parseAccountNumber(text)).toBeNull();
  });

  it("ignores surrounding whitespace only", () => {
    expect(parseAccountNumber(" 4020 ")).toBe(4020);
    expect(parseAccountNumber("40 20")).toBeNull();
  });

  it("formats the label as number, en dash and name", () => {
    expect(formatAccountLabel(4020, "Erlöse 20 %")).toBe("4020 – Erlöse 20 %");
  });
});
