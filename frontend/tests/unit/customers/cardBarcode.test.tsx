import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { validate } from "../../../src/sections/articles/ean";
import { CardBarcode, ean13Modules } from "../../../src/sections/customers/cardBarcode";

// The standard EAN-13 encoding (GS1 General Specifications), written out here independently of the module under test.
// L (odd) and G (even) patterns for the left half, R for the right half; `1` is a bar, `0` a space.
const L = [
  "0001101",
  "0011001",
  "0010011",
  "0111101",
  "0100011",
  "0110001",
  "0101111",
  "0111011",
  "0110111",
  "0001011",
];
const G = [
  "0100111",
  "0110011",
  "0011011",
  "0100001",
  "0011101",
  "0111001",
  "0000101",
  "0010001",
  "0001001",
  "0010111",
];
const R = [
  "1110010",
  "1100110",
  "1101100",
  "1000010",
  "1011100",
  "1001110",
  "1010000",
  "1000100",
  "1001000",
  "1110100",
];
// The parity of the six left digits, by the first digit (the number system).
const PARITY_BY_FIRST_DIGIT = [
  "LLLLLL",
  "LLGLGG",
  "LLGGLG",
  "LLGGGL",
  "LGLLGG",
  "LGGLLG",
  "LGGGLL",
  "LGLGLG",
  "LGLGGL",
  "LGGLGL",
];

/** The expected 95 modules, built from the standard tables. */
function expectedModules(ean: string): string {
  const d = ean.split("").map(Number);
  const parity = PARITY_BY_FIRST_DIGIT[d[0]!]!;
  let out = "101";
  for (let i = 1; i <= 6; i++) out += parity[i - 1] === "L" ? L[d[i]!] : G[d[i]!];
  out += "01010";
  for (let i = 7; i <= 12; i++) out += R[d[i]!];
  return out + "101";
}

// 4006381333931 is the GS1 example (first digit 4, parity LGLLGG); the card numbers are built with a valid check digit:
// 2147391123456 (check digit 6) and 2147391987652 (check digit 2), both in the card range 2147391.
const CASES = ["4006381333931", "2147391123456", "2147391987652"];

describe("cardBarcode EAN-13 encoder", () => {
  it.each(CASES)("%s has a valid check digit (precondition of the fixtures)", (ean) => {
    expect(validate(ean)).toBe("valid");
  });

  it.each(CASES)("%s encodes 95 modules with guards, centre and the standard parity", (ean) => {
    const modules = ean13Modules(ean);
    expect(modules).toHaveLength(95);
    expect(modules.slice(0, 3)).toBe("101");
    expect(modules.slice(45, 50)).toBe("01010");
    expect(modules.slice(92, 95)).toBe("101");
    expect(modules).toBe(expectedModules(ean));
  });

  it("uses the parity pattern of the first digit for the left half", () => {
    // First digit 4 is LGLLGG: digits 1, 3, 4 odd (L) and 2, 5, 6 even (G).
    const ean = "4006381333931";
    const modules = ean13Modules(ean);
    const left = modules.slice(3, 45);
    const digits = ean.slice(1, 7).split("").map(Number);
    const expectedLeft = [L, G, L, L, G, G].map((table, i) => table[digits[i]!]).join("");
    expect(left).toBe(expectedLeft);
  });

  it("renders the modules as bars: the bar widths add up to the module count of 1s", () => {
    const number = "2147391123456";
    const { container } = render(<CardBarcode number={number} />);
    const svg = screen.getByRole("img", { name: /2147391 12345 6/ });
    expect(svg.tagName.toLowerCase()).toBe("svg");
    const bars = Array.from(container.querySelectorAll("rect"));
    const barModules = bars.reduce((sum, rect) => sum + Number(rect.getAttribute("width")), 0);
    const ones = ean13Modules(number)
      .split("")
      .filter((m) => m === "1").length;
    expect(barModules).toBe(ones);
  });
});
