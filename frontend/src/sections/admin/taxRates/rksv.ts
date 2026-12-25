import type { components } from "../../../api/schema";
import { t } from "../../../i18n/de";

/** The RKSV tax category as the API spells it (feature 012, research R16). */
export type RksvCategory = components["schemas"]["RksvCategory"];

export type RksvLetter = "A" | "B" | "C" | "D" | "E";

/** The five categories in the order of their letters, A to E (the order of the options in the form). */
export const RKSV_OPTIONS: readonly { value: RksvCategory; letter: RksvLetter }[] = [
  { value: "normal", letter: "A" },
  { value: "reduced1", letter: "B" },
  { value: "reduced2", letter: "C" },
  { value: "zero", letter: "D" },
  { value: "special", letter: "E" },
];

/** The letter a category prints as (the marker of the tax table on receipts). */
export function rksvLetter(category: RksvCategory | null | undefined): RksvLetter | null {
  return RKSV_OPTIONS.find((option) => option.value === category)?.letter ?? null;
}

/** "Normal (A)", "Ermäßigt 1 (B)", … */
export function rksvLabel(letter: RksvLetter): string {
  return t(`taxRates.rksv.${letter}`);
}
