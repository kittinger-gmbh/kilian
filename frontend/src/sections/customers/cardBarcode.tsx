import { t } from "../../i18n/de";
import { groupCardNumber } from "./cardNumber";
import styles from "./CustomerDetailsPage.module.css";

/** The left-hand digit patterns (odd parity); the right-hand ones are their complements. */
const LEFT_ODD = [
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
const LEFT_EVEN = [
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
const RIGHT = [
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
/** Which digits of the left half use the odd (L) or even (G) pattern, by the first digit. */
const PARITY = [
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

/** The 95 modules of an EAN-13 (guards included), `1` a bar, `0` a space. */
export function ean13Modules(ean: string): string {
  const digits = ean.split("").map(Number);
  const parity = PARITY[digits[0]!]!;
  let modules = "101";
  for (let i = 1; i <= 6; i++) {
    const digit = digits[i]!;
    modules += parity[i - 1] === "L" ? LEFT_ODD[digit]! : LEFT_EVEN[digit]!;
  }
  modules += "01010";
  for (let i = 7; i <= 12; i++) {
    modules += RIGHT[digits[i]!]!;
  }
  return `${modules}101`;
}

/** The card number as a barcode image (an inline SVG, named "Strichcode …" for assistive technology). */
export function CardBarcode({ number }: { number: string }) {
  const modules = ean13Modules(number);
  const quietZone = 9;
  const bars: { x: number; width: number }[] = [];
  for (let i = 0; i < modules.length; i++) {
    if (modules[i] !== "1") continue;
    const last = bars[bars.length - 1];
    if (last && last.x + last.width === i + quietZone) last.width += 1;
    else bars.push({ x: i + quietZone, width: 1 });
  }
  const width = modules.length + quietZone * 2;
  return (
    <svg
      className={styles.barcode}
      role="img"
      aria-label={t("customers.details.barcode", { number: groupCardNumber(number) })}
      viewBox={`0 0 ${width} 66`}
      preserveAspectRatio="xMidYMid meet"
      focusable="false"
    >
      {bars.map((bar) => (
        <rect key={bar.x} x={bar.x} y={0} width={bar.width} height={50} fill="currentColor" />
      ))}
      <text x={width / 2} y={63} textAnchor="middle" fontSize="9" fill="currentColor">
        {groupCardNumber(number)}
      </text>
    </svg>
  );
}
