import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { SearchableSelect, type SelectGroup } from "../../../src/components/SearchableSelect";

const VENDORS = [
  { value: "v1", label: "Dekowelt" },
  { value: "v2", label: "Papierhaus" },
  { value: "v3", label: "Altlast", isActive: false },
];

const GROUPS: SelectGroup[] = [
  { label: "Lagerorte", options: [{ value: "location:1", label: "Hauptlager" }] },
  {
    label: "Lieferanten",
    options: [
      { value: "vendor:1", label: "Dekowelt" },
      { value: "vendor:2", label: "Papierhaus" },
    ],
  },
];

function Harness({
  initial = "",
  onChange,
  groups,
}: {
  initial?: string;
  onChange?: (value: string) => void;
  groups?: SelectGroup[];
}) {
  const [value, setValue] = useState(initial);
  return (
    <>
      <SearchableSelect
        label="Lieferant"
        value={value}
        onChange={(next) => {
          setValue(next);
          onChange?.(next);
        }}
        options={groups ? undefined : VENDORS}
        groups={groups}
        allLabel="Alle Lieferanten"
      />
      <button type="button">danach</button>
    </>
  );
}

const trigger = () => screen.getByRole("combobox", { name: /Lieferant/ });

describe("SearchableSelect", () => {
  it("shows the current choice and opens a popup with a focused search box", async () => {
    const user = userEvent.setup();
    render(<Harness initial="v2" />);
    expect(trigger().textContent).toContain("Papierhaus");
    expect(trigger().getAttribute("aria-expanded")).toBe("false");

    await user.click(trigger());
    expect(trigger().getAttribute("aria-expanded")).toBe("true");
    expect(document.activeElement).toBe(
      screen.getByRole("textbox", { name: "Lieferant durchsuchen" }),
    );
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual([
      "Alle Lieferanten",
      "Dekowelt",
      "Papierhaus",
      "Altlast (deaktiviert)",
    ]);
    expect(screen.getByRole("option", { name: "Papierhaus" }).getAttribute("aria-selected")).toBe(
      "true",
    );
  });

  it("filters by case-insensitive substring and shows 'Keine Treffer.'", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(trigger());
    const search = screen.getByRole("textbox", { name: "Lieferant durchsuchen" });

    await user.type(search, "HAUS");
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual(["Papierhaus"]);

    await user.clear(search);
    await user.type(search, "deaktiv");
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual([
      "Altlast (deaktiviert)",
    ]);

    await user.clear(search);
    await user.type(search, "xyz");
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual(["Keine Treffer."]);
    expect(screen.getByRole("option").getAttribute("aria-disabled")).toBe("true");
  });

  it("chooses with a click and closes", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    await user.click(trigger());
    await user.click(screen.getByRole("option", { name: "Dekowelt" }));
    expect(onChange).toHaveBeenCalledWith("v1");
    expect(screen.queryByRole("listbox")).toBeNull();
    expect(trigger().textContent).toContain("Dekowelt");
    expect(document.activeElement).toBe(trigger());
  });

  it("chooses the 'Alle' entry as the empty value", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness initial="v1" onChange={onChange} />);
    await user.click(trigger());
    await user.click(screen.getByRole("option", { name: "Alle Lieferanten" }));
    expect(onChange).toHaveBeenCalledWith("");
    expect(trigger().textContent).toContain("Alle Lieferanten");
  });

  it("works with the keyboard: arrows, Home, End, Enter", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    trigger().focus();
    await user.keyboard("{ArrowDown}");
    const search = screen.getByRole("textbox", { name: "Lieferant durchsuchen" });
    expect(search.getAttribute("aria-activedescendant")).toBe(screen.getAllByRole("option")[0]?.id);

    await user.keyboard("{ArrowDown}{ArrowDown}");
    expect(search.getAttribute("aria-activedescendant")).toBe(screen.getAllByRole("option")[2]?.id);
    await user.keyboard("{End}");
    expect(search.getAttribute("aria-activedescendant")).toBe(screen.getAllByRole("option")[3]?.id);
    await user.keyboard("{Home}");
    expect(search.getAttribute("aria-activedescendant")).toBe(screen.getAllByRole("option")[0]?.id);
    await user.keyboard("{ArrowDown}{Enter}");
    expect(onChange).toHaveBeenCalledWith("v1");
    expect(document.activeElement).toBe(trigger());
  });

  it("closes with Escape and returns focus to the button without a change", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    await user.click(trigger());
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("listbox")).toBeNull();
    expect(document.activeElement).toBe(trigger());
    expect(onChange).not.toHaveBeenCalled();
  });

  it("starts a search when a letter is typed on the closed button", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    trigger().focus();
    await user.keyboard("pap");
    expect(
      (screen.getByRole("textbox", { name: "Lieferant durchsuchen" }) as HTMLInputElement).value,
    ).toBe("pap");
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual(["Papierhaus"]);
  });

  it("closes when focus leaves or the page is clicked elsewhere", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(trigger());
    await user.tab();
    expect(screen.queryByRole("listbox")).toBeNull();
    await user.click(trigger());
    await user.click(document.body);
    expect(screen.queryByRole("listbox")).toBeNull();
  });

  it("shows option groups with headers and hides groups without matches", async () => {
    const user = userEvent.setup();
    render(<Harness groups={GROUPS} />);
    await user.click(trigger());
    const locations = screen.getByRole("group", { name: "Lagerorte" });
    const vendors = screen.getByRole("group", { name: "Lieferanten" });
    expect(within(locations).getAllByRole("option")).toHaveLength(1);
    expect(within(vendors).getAllByRole("option")).toHaveLength(2);

    await user.type(screen.getByRole("textbox", { name: "Lieferant durchsuchen" }), "papier");
    expect(screen.queryByRole("group", { name: "Lagerorte" })).toBeNull();
    expect(
      within(screen.getByRole("group", { name: "Lieferanten" })).getAllByRole("option"),
    ).toHaveLength(1);
  });

  it("finds a text with a no-break space when the search uses a normal space", async () => {
    const user = userEvent.setup();
    render(
      <SearchableSelect
        label="Steuersatz"
        value=""
        onChange={() => undefined}
        options={[
          { value: "r7", label: "7,5\u00a0%" },
          { value: "r20", label: "20\u00a0%" },
        ]}
      />,
    );
    await user.click(screen.getByRole("combobox", { name: /^Steuersatz/ }));
    await user.type(screen.getByRole("textbox", { name: "Steuersatz durchsuchen" }), "7,5 %");
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual(["7,5\u00a0%"]);
  });

  it("marks the button aria-invalid while invalid", () => {
    const { rerender } = render(
      <SearchableSelect label="Lieferant" value="" onChange={() => undefined} options={VENDORS} />,
    );
    expect(trigger().getAttribute("aria-invalid")).toBeNull();
    rerender(
      <SearchableSelect
        label="Lieferant"
        value=""
        onChange={() => undefined}
        options={VENDORS}
        invalid
      />,
    );
    expect(trigger().getAttribute("aria-invalid")).toBe("true");
  });

  it("has no accessibility violations closed and open", async () => {
    const user = userEvent.setup();
    const { container } = render(<Harness groups={GROUPS} />);
    expect((await axe(container)).violations).toEqual([]);
    await user.click(trigger());
    expect((await axe(container)).violations).toEqual([]);
    await user.type(screen.getByRole("textbox", { name: "Lieferant durchsuchen" }), "xyz");
    expect((await axe(container)).violations).toEqual([]);
  });

  it("is a focusable div, not a native button (Safari skips buttons with Tab)", () => {
    render(<Harness />);
    expect(trigger().tagName).not.toBe("BUTTON");
    expect(trigger().getAttribute("tabindex")).toBe("0");
  });

  it("when disabled: aria-disabled, no tabindex, and neither click nor keys open it", async () => {
    const user = userEvent.setup();
    render(
      <SearchableSelect
        label="Lieferant"
        value=""
        onChange={() => undefined}
        options={VENDORS}
        disabled
      />,
    );
    expect(trigger().getAttribute("aria-disabled")).toBe("true");
    expect(trigger().hasAttribute("tabindex")).toBe(false);
    await user.click(trigger());
    expect(screen.queryByRole("listbox")).toBeNull();
    trigger().focus();
    await user.keyboard("{ArrowDown}");
    expect(screen.queryByRole("listbox")).toBeNull();
  });

  it("focuses the combobox when its visible label is clicked", async () => {
    const user = userEvent.setup();
    render(
      <>
        <label id="vendor-label" htmlFor="vendor">
          Lieferant
        </label>
        <SearchableSelect
          id="vendor"
          label="Lieferant"
          labelledBy="vendor-label"
          value=""
          onChange={() => undefined}
          options={VENDORS}
        />
      </>,
    );
    await user.click(screen.getByText("Lieferant", { selector: "label" }));
    expect(document.activeElement).toBe(trigger());
    expect(screen.queryByRole("listbox")).toBeNull();
  });

  describe("disabled options", () => {
    const PRINTERS = [
      { value: "p1", label: "Kasse" },
      { value: "p2", label: "Lager Keller – Ausgeschaltet", disabled: true },
      { value: "p3", label: "Büro" },
      { value: "p4", label: "Lager Dach – Nicht verbunden", disabled: true },
    ];

    function PrinterHarness({
      onChange = () => undefined,
      initial = "",
      options = PRINTERS,
    }: {
      onChange?: (value: string) => void;
      initial?: string;
      options?: typeof PRINTERS;
    }) {
      const [value, setValue] = useState(initial);
      return (
        <SearchableSelect
          label="Drucker"
          value={value}
          onChange={(next) => {
            setValue(next);
            onChange(next);
          }}
          options={options}
          placeholder="Drucker wählen"
        />
      );
    }
    const printerTrigger = () => screen.getByRole("combobox", { name: /Drucker/ });
    const activeId = () =>
      screen
        .getByRole("textbox", { name: "Drucker durchsuchen" })
        .getAttribute("aria-activedescendant");

    it("lists them with aria-disabled, muted, and still finds them by search", async () => {
      const user = userEvent.setup();
      render(<PrinterHarness />);
      await user.click(printerTrigger());
      const disabled = screen.getByRole("option", { name: "Lager Keller – Ausgeschaltet" });
      expect(disabled.getAttribute("aria-disabled")).toBe("true");
      expect(screen.getByRole("option", { name: "Kasse" }).hasAttribute("aria-disabled")).toBe(
        false,
      );
      await user.type(screen.getByRole("textbox", { name: "Drucker durchsuchen" }), "keller");
      expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual([
        "Lager Keller – Ausgeschaltet",
      ]);
    });

    it("cannot be chosen by click", async () => {
      const user = userEvent.setup();
      const onChange = vi.fn();
      render(<PrinterHarness onChange={onChange} />);
      await user.click(printerTrigger());
      await user.click(screen.getByRole("option", { name: "Lager Keller – Ausgeschaltet" }));
      expect(onChange).not.toHaveBeenCalled();
      expect(screen.getByRole("listbox")).toBeTruthy();
    });

    it("is skipped by arrows, Page keys, Home and End and cannot be chosen by Enter", async () => {
      const user = userEvent.setup();
      const onChange = vi.fn();
      render(<PrinterHarness onChange={onChange} />);
      printerTrigger().focus();
      await user.keyboard("{ArrowDown}");
      const options = () => screen.getAllByRole("option");
      expect(activeId()).toBe(options()[0]?.id);
      await user.keyboard("{ArrowDown}");
      expect(activeId()).toBe(options()[2]?.id);
      await user.keyboard("{ArrowDown}");
      expect(activeId()).toBe(options()[2]?.id);
      await user.keyboard("{ArrowUp}");
      expect(activeId()).toBe(options()[0]?.id);
      await user.keyboard("{End}");
      expect(activeId()).toBe(options()[2]?.id);
      await user.keyboard("{Home}");
      expect(activeId()).toBe(options()[0]?.id);
      await user.keyboard("{PageDown}");
      expect(activeId()).toBe(options()[2]?.id);
      await user.keyboard("{PageUp}");
      expect(activeId()).toBe(options()[0]?.id);
      await user.keyboard("{ArrowDown}{Enter}");
      expect(onChange).toHaveBeenCalledWith("p3");
    });

    it("does not choose anything on Enter when only disabled options remain", async () => {
      const user = userEvent.setup();
      const onChange = vi.fn();
      render(<PrinterHarness onChange={onChange} />);
      await user.click(printerTrigger());
      await user.type(screen.getByRole("textbox", { name: "Drucker durchsuchen" }), "lager");
      await user.keyboard("{Enter}");
      expect(onChange).not.toHaveBeenCalled();
      expect(screen.getByRole("listbox")).toBeTruthy();
    });

    it("starts on the first enabled option when the first ones are disabled", async () => {
      const user = userEvent.setup();
      render(
        <PrinterHarness
          options={[
            { value: "p2", label: "Aus", disabled: true },
            { value: "p1", label: "Kasse" },
          ]}
        />,
      );
      printerTrigger().focus();
      await user.keyboard("{ArrowDown}");
      expect(activeId()).toBe(screen.getAllByRole("option")[1]?.id);
    });

    it("shows a disabled option as the current value and has no axe violations", async () => {
      const user = userEvent.setup();
      const { container } = render(<PrinterHarness initial="p2" />);
      expect(printerTrigger().textContent).toContain("Lager Keller");
      await user.click(printerTrigger());
      expect((await axe(container)).violations).toEqual([]);
    });
  });
});
