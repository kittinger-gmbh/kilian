import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

/** The option texts of a `SearchableSelect` (opens it, reads the listbox, closes it again). */
export async function optionTextsOf(combobox: HTMLElement): Promise<string[]> {
  await userEvent.click(combobox);
  const texts = screen.getAllByRole("option").map((option) => option.textContent ?? "");
  await userEvent.keyboard("{Escape}");
  return texts;
}

/** Chooses the option with this exact text in a `SearchableSelect`. */
export async function chooseOption(combobox: HTMLElement, name: string): Promise<void> {
  await userEvent.click(combobox);
  await userEvent.click(screen.getByRole("option", { name }));
}

/** Chooses the first option of a `SearchableSelect` whose text matches the pattern (for labels built from data). */
export async function chooseMatching(combobox: HTMLElement, pattern: RegExp): Promise<void> {
  await userEvent.click(combobox);
  await userEvent.click(screen.getByRole("option", { name: pattern }));
}
