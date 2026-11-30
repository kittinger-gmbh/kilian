// Denomination rows of the closing screen (feature 010, US2, research R7): the count is a frontend helper only. The
// screen sums the counts into the counted total and sends only that total; the backend never receives or stores counts.
import type { MessageKey } from "../../i18n/de";
import { countedTotalCents, denominationValueCents, type DenominationKey } from "./posMath";

/** One row of the denomination grid: `id` is the key of the fixture (`denominationsCents`), `labelKey` its German text. */
export interface Denomination {
  id: DenominationKey;
  cents: number;
  labelKey: MessageKey;
}

const ORDER: readonly DenominationKey[] = [
  "n500",
  "n200",
  "n100",
  "n50",
  "n20",
  "n10",
  "n5",
  "c200",
  "c100",
  "c50",
  "c20",
  "c10",
  "c5",
  "c2",
  "c1",
];

/** The denominations, largest first: 500 € down to 1 Cent. */
export const DENOMINATIONS: readonly Denomination[] = ORDER.map((id) => ({
  id,
  cents: denominationValueCents(id),
  labelKey: `pos.denom.${id}` as const,
}));

/** How many notes or coins of each denomination were counted; a missing entry is 0. */
export type DenominationCounts = Partial<Record<DenominationKey, number>>;

/** The value of `count` notes or coins of one denomination, in cents. */
export function subtotalCents(id: DenominationKey, count: number): number {
  return denominationValueCents(id) * count;
}

/** The counted total of a count sheet in cents: the sum of its subtotals. */
export function totalCents(counts: DenominationCounts): number {
  return countedTotalCents(counts);
}

/**
 * Reads the text of a count field: whole numbers from 0, an empty field is 0. Anything else (a sign, a decimal comma or
 * point, letters) is null, so the field refuses it.
 */
export function parseCount(text: string): number | null {
  if (text === "") return 0;
  return /^\d+$/.test(text) ? Number(text) : null;
}
