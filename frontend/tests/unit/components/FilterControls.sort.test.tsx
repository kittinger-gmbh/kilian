import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { FilterInput, FilterSelect } from "../../../src/components/FilterControls";

const sort = { column: "Lieferant", state: "off" as const, onChange: () => {} };
const button = () => screen.getByRole("button", { name: "Nach Lieferant aufsteigend sortieren" });

describe("FilterControls sort slot", () => {
  it("puts the button right after a text filter in the filter row", () => {
    render(<FilterInput stacked={false} text="Lieferant" sort={sort} />);
    const input = screen.getByRole("textbox", { name: "Filter Lieferant" });
    expect(input.parentElement).toBe(button().parentElement);
    expect(input.compareDocumentPosition(button()) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("keeps the label above and the button beside the control when stacked", () => {
    render(<FilterInput stacked text="Lieferant" sort={sort} />);
    const input = screen.getByLabelText("Lieferant");
    const row = button().parentElement;
    expect(row).toBe(input.parentElement);
    expect(row?.contains(screen.getByText("Lieferant", { selector: "label" }))).toBe(false);
  });

  it("renders the button beside a select filter", () => {
    render(
      <FilterSelect
        stacked={false}
        text="Lieferant"
        value=""
        onChange={() => {}}
        options={[]}
        allLabel="Alle"
        sort={sort}
      />,
    );
    expect(button()).toBeTruthy();
  });

  it("renders nothing extra without the prop", () => {
    render(<FilterInput stacked={false} text="Lieferant" />);
    expect(screen.queryByRole("button")).toBeNull();
  });
});
