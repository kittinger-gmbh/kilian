import { useState, type FormEvent } from "react";
import { MemoryRouter } from "react-router";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { t } from "../../../src/i18n/de";
import { formatForDisplay } from "../../../src/sections/articles/ean";
import { EanListField } from "../../../src/sections/articles/EanListField";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "EAN list field"; design guidelines 3f):
//   - one EAN: badge "Haupt-EAN", no radio button.
//   - two or more: radio group with the visually hidden legend "Haupt-EAN (für Etiketten)", each radio named
//     "{ean} als Haupt-EAN"; the checked row also shows the badge. Arrow keys move within the group.
//   - the first EAN added to an empty list is main; adding keeps the main EAN.
//   - removing the main EAN checks the first remaining EAN and announces "Neue Haupt-EAN: {ean}." (role status).
//   - the generated placeholder is never selectable: listed last, no radio; on an empty list it reads "wird Haupt-EAN".
//   - the main EAN is listed first, the others in the order they were added.

const VALID = "4006381333931";
const VALID_EAN8 = "96385074";
const CUSTOM_A = "2100000000005";

/** The field's value as the form page holds it, including the main EAN. */
interface Value {
  eans: string[];
  generateCustomEan: boolean;
  mainEan: string | null;
}

/** The field inside a real form. The main EAN travels with the value; the field gets it through `mainProps`. */
function Harness({
  initial = { eans: [], generateCustomEan: false, mainEan: null },
}: {
  initial?: Value;
}) {
  const [value, setValue] = useState<Value>(initial);
  const mainProps = { mainEan: value.mainEan };
  const submit = (event: FormEvent) => event.preventDefault();
  return (
    <MemoryRouter>
      <form onSubmit={submit}>
        <EanListField
          eans={value.eans}
          generateCustomEan={value.generateCustomEan}
          onChange={(next) => setValue((previous) => ({ ...previous, ...next }))}
          {...mainProps}
        />
        <button type="submit">Speichern</button>
      </form>
    </MemoryRouter>
  );
}

const printed = (ean: string) => formatForDisplay(ean);
const list = () => screen.getByRole("list");
const input = () => screen.getByRole("textbox", { name: t("articles.ean.label") });
const addButton = () => screen.getByRole("button", { name: t("articles.ean.add") });
const generateButton = () => screen.getByRole("button", { name: t("articles.ean.generate") });
const radioFor = (ean: string) =>
  screen.getByRole("radio", { name: t("articles.ean.main.radio", { ean: printed(ean) }) });
const badge = () => t("articles.ean.main.badge");

/** Types an EAN and presses the add button. */
async function add(ean: string) {
  await userEvent.type(input(), ean);
  await userEvent.click(addButton());
}

/** The EANs in the order the list shows them: the printed digits of each row, or its text for a placeholder. */
function listedOrder(): string[] {
  return within(list())
    .getAllByRole("listitem")
    .map((row) => {
      const match = [VALID, VALID_EAN8, CUSTOM_A].find((ean) =>
        (row.textContent ?? "").startsWith(printed(ean)),
      );
      return match ?? (row.textContent ?? "").trim();
    });
}

describe("EanListField: main EAN (US2)", () => {
  it("shows the badge 'Haupt-EAN' for one EAN and no radio button", () => {
    render(<Harness initial={{ eans: [VALID], generateCustomEan: false, mainEan: VALID }} />);

    expect(within(list()).getByText(badge())).toBeTruthy();
    expect(screen.queryByRole("radio")).toBeNull();
    expect(screen.queryByRole("group", { name: t("articles.ean.main.legend") })).toBeNull();
  });

  it("shows a radio group with the hidden legend and one radio per EAN for two or more EANs", () => {
    render(
      <Harness initial={{ eans: [VALID, CUSTOM_A], generateCustomEan: false, mainEan: VALID }} />,
    );

    const group = screen.getByRole("group", { name: t("articles.ean.main.legend") });
    expect(within(group).getAllByRole("radio")).toHaveLength(2);
    expect((radioFor(VALID) as HTMLInputElement).checked).toBe(true);
    expect((radioFor(CUSTOM_A) as HTMLInputElement).checked).toBe(false);
    // The checked row also shows the badge, so the state is not only the radio.
    const checkedRow = radioFor(VALID).closest("li")!;
    expect(within(checkedRow).getByText(badge())).toBeTruthy();
    expect(within(radioFor(CUSTOM_A).closest("li")!).queryByText(badge())).toBeNull();
  });

  it("makes the first EAN added to an empty list the main EAN, and keeps it when another is added", async () => {
    render(<Harness />);

    await add(VALID);
    expect(within(list()).getByText(badge())).toBeTruthy();
    expect(screen.queryByRole("radio")).toBeNull();

    await add(CUSTOM_A);
    expect((radioFor(VALID) as HTMLInputElement).checked).toBe(true);
    expect((radioFor(CUSTOM_A) as HTMLInputElement).checked).toBe(false);
  });

  it("checks the first remaining EAN when the main EAN is removed and announces it", async () => {
    render(
      <Harness
        initial={{ eans: [VALID, VALID_EAN8, CUSTOM_A], generateCustomEan: false, mainEan: VALID }}
      />,
    );

    await userEvent.click(
      screen.getByRole("button", { name: t("articles.ean.remove", { ean: VALID }) }),
    );

    expect((radioFor(VALID_EAN8) as HTMLInputElement).checked).toBe(true);
    expect(screen.getByRole("status").textContent).toBe(
      t("articles.ean.main.changed", { ean: printed(VALID_EAN8) }),
    );
  });

  it("lists the generated placeholder last without a radio", async () => {
    render(<Harness initial={{ eans: [VALID], generateCustomEan: false, mainEan: VALID }} />);

    await userEvent.click(generateButton());

    const placeholder = within(list()).getByText(t("articles.ean.pending")).closest("li")!;
    expect(within(placeholder).queryByRole("radio")).toBeNull();
    expect(listedOrder()).toEqual([VALID, t("articles.ean.pending")]);
    expect(screen.queryByRole("radio")).toBeNull();
  });

  it("says 'wird Haupt-EAN' on the placeholder of an empty list", async () => {
    render(<Harness />);

    await userEvent.click(generateButton());

    expect(within(list()).getByText(t("articles.ean.main.pending"))).toBeTruthy();
  });

  it("lists the main EAN first and the others in the order they were added", () => {
    render(
      <Harness
        initial={{ eans: [CUSTOM_A, VALID_EAN8, VALID], generateCustomEan: false, mainEan: VALID }}
      />,
    );

    expect(listedOrder()).toEqual([VALID, CUSTOM_A, VALID_EAN8]);
  });

  it("moves the main EAN with the arrow keys within the radio group", async () => {
    render(
      <Harness initial={{ eans: [VALID, VALID_EAN8], generateCustomEan: false, mainEan: VALID }} />,
    );

    radioFor(VALID).focus();
    await userEvent.keyboard("{ArrowDown}");

    expect((radioFor(VALID_EAN8) as HTMLInputElement).checked).toBe(true);
    expect((radioFor(VALID) as HTMLInputElement).checked).toBe(false);
    expect(within(radioFor(VALID_EAN8).closest("li")!).getByText(badge())).toBeTruthy();
  });

  it("has no axe violations with the radio group and the badges", async () => {
    const { container } = render(
      <Harness initial={{ eans: [VALID, CUSTOM_A], generateCustomEan: false, mainEan: VALID }} />,
    );
    // The radio group is part of what is checked, so it must be there before axe runs.
    expect(screen.getByRole("group", { name: t("articles.ean.main.legend") })).toBeTruthy();

    expect((await axe(container)).violations).toEqual([]);
  });
});
