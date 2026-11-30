import { useState } from "react";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { SegmentedControl } from "../../../src/components/SegmentedControl";

// Contract (ui-routes.md, evaluation page): `role="radiogroup"` labelled "Anzeige", one `role="radio"` per option with
// `aria-checked`; roving tabindex; arrow keys move and select with wrap-around; Home/End jump to the first/last option.

type Mode = "all" | "diff" | "missing";
const options: { value: Mode; label: string }[] = [
  { value: "all", label: "Alle anzeigen" },
  { value: "diff", label: "Nur Differenzen anzeigen" },
  { value: "missing", label: "Nur Fehlende anzeigen" },
];

function Harness({
  initial = "all",
  onChange,
}: {
  initial?: Mode;
  onChange?: (value: Mode) => void;
}) {
  const [value, setValue] = useState<Mode>(initial);
  return (
    <>
      <button type="button">Davor</button>
      <SegmentedControl
        label="Anzeige"
        options={options}
        value={value}
        onChange={(next) => {
          setValue(next);
          onChange?.(next);
        }}
      />
      <button type="button">Danach</button>
    </>
  );
}

const radio = (name: string) => screen.getByRole("radio", { name });

// Tab from the button before the group into it (lands on the checked option).
async function enterGroup(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole("button", { name: "Davor" }));
  await user.tab();
}

describe("SegmentedControl", () => {
  it("renders a labelled radiogroup with one radio per option and aria-checked on the value", () => {
    render(<Harness initial="diff" />);

    expect(screen.getByRole("radiogroup", { name: "Anzeige" })).toBeTruthy();
    expect(screen.getAllByRole("radio")).toHaveLength(3);
    expect(radio("Alle anzeigen").getAttribute("aria-checked")).toBe("false");
    expect(radio("Nur Differenzen anzeigen").getAttribute("aria-checked")).toBe("true");
    expect(radio("Nur Fehlende anzeigen").getAttribute("aria-checked")).toBe("false");
  });

  it("uses a roving tabindex: only the checked option is tabbable", () => {
    render(<Harness initial="diff" />);

    expect(radio("Alle anzeigen").getAttribute("tabindex")).toBe("-1");
    expect(radio("Nur Differenzen anzeigen").getAttribute("tabindex")).toBe("0");
    expect(radio("Nur Fehlende anzeigen").getAttribute("tabindex")).toBe("-1");
  });

  it("Tab enters the group on the checked option and leaves it with the next Tab", async () => {
    const user = userEvent.setup();
    render(<Harness initial="diff" />);

    await user.click(screen.getByRole("button", { name: "Davor" }));
    await user.tab();
    expect(document.activeElement).toBe(radio("Nur Differenzen anzeigen"));
    await user.tab();
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Danach" }));
  });

  it("clicking an option selects it", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);

    await user.click(radio("Nur Fehlende anzeigen"));

    expect(onChange).toHaveBeenCalledWith("missing");
    expect(radio("Nur Fehlende anzeigen").getAttribute("aria-checked")).toBe("true");
  });

  it("ArrowRight and ArrowDown move focus and selection forward, wrapping at the end", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);

    await enterGroup(user);
    await user.keyboard("{ArrowRight}");
    expect(document.activeElement).toBe(radio("Nur Differenzen anzeigen"));
    expect(radio("Nur Differenzen anzeigen").getAttribute("aria-checked")).toBe("true");
    await user.keyboard("{ArrowDown}");
    expect(document.activeElement).toBe(radio("Nur Fehlende anzeigen"));
    await user.keyboard("{ArrowRight}");
    expect(document.activeElement).toBe(radio("Alle anzeigen"));
    expect(onChange.mock.calls.map((c) => c[0])).toEqual(["diff", "missing", "all"]);
  });

  it("ArrowLeft and ArrowUp move backwards, wrapping at the start", async () => {
    const user = userEvent.setup();
    render(<Harness />);

    await enterGroup(user);
    await user.keyboard("{ArrowLeft}");
    expect(document.activeElement).toBe(radio("Nur Fehlende anzeigen"));
    expect(radio("Nur Fehlende anzeigen").getAttribute("aria-checked")).toBe("true");
    await user.keyboard("{ArrowUp}");
    expect(document.activeElement).toBe(radio("Nur Differenzen anzeigen"));
  });

  it("Home and End jump to the first and last option", async () => {
    const user = userEvent.setup();
    render(<Harness initial="diff" />);

    await enterGroup(user);
    await user.keyboard("{End}");
    expect(document.activeElement).toBe(radio("Nur Fehlende anzeigen"));
    expect(radio("Nur Fehlende anzeigen").getAttribute("aria-checked")).toBe("true");
    await user.keyboard("{Home}");
    expect(document.activeElement).toBe(radio("Alle anzeigen"));
    expect(radio("Alle anzeigen").getAttribute("aria-checked")).toBe("true");
  });

  it("moves the roving tabindex with the selection", async () => {
    const user = userEvent.setup();
    render(<Harness />);

    await enterGroup(user);
    await user.keyboard("{ArrowRight}");

    expect(radio("Alle anzeigen").getAttribute("tabindex")).toBe("-1");
    expect(radio("Nur Differenzen anzeigen").getAttribute("tabindex")).toBe("0");
  });

  it("disabled: segments are inert, the group is marked disabled and onChange never fires", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(
      <SegmentedControl
        label="Anzeige"
        options={options}
        value="all"
        onChange={onChange}
        disabled
      />,
    );

    expect(screen.getByRole("radiogroup").getAttribute("aria-disabled")).toBe("true");
    expect((radio("Nur Differenzen anzeigen") as HTMLButtonElement).disabled).toBe(true);
    expect(radio("Alle anzeigen").getAttribute("aria-checked")).toBe("true");
    await user.click(radio("Nur Differenzen anzeigen"));
    await user.tab();
    expect(document.activeElement === radio("Alle anzeigen")).toBe(false);
    expect(onChange).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    const { container } = render(<Harness />);
    expect((await axe(container)).violations).toEqual([]);
  });
});
