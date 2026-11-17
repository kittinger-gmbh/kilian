import { render, screen } from "@testing-library/react";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { Badge } from "../../../src/components/Badge";

describe("Badge", () => {
  it("renders its text in a span", () => {
    render(<Badge>Deaktiviert</Badge>);

    const badge = screen.getByText("Deaktiviert");
    expect(badge.tagName).toBe("SPAN");
  });

  it("is neutral by default and tone and class name change only the classes", () => {
    const { rerender } = render(<Badge>A</Badge>);
    const neutral = screen.getByText("A").className;

    rerender(
      <Badge tone="danger" className="extra">
        A
      </Badge>,
    );
    const danger = screen.getByText("A");

    expect(danger.className).not.toBe(neutral);
    expect(danger.classList.contains("extra")).toBe(true);
    expect(danger.getAttribute("role")).toBeNull();
    expect(danger.getAttribute("tabindex")).toBeNull();
  });

  it("has no accessibility violations in any tone", async () => {
    const { container } = render(
      <p>
        {(["neutral", "info", "success", "warning", "danger", "accent"] as const).map((tone) => (
          <Badge key={tone} tone={tone}>
            {tone}
          </Badge>
        ))}
      </p>,
    );

    expect((await axe(container)).violations).toEqual([]);
  });
});
