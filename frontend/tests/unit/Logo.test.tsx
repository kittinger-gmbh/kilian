import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Logo } from "../../src/shell/Logo";

describe("Logo", () => {
  it("shows the full logo from 768 px up and the icon below, using a picture element", () => {
    const { container } = render(<Logo />);

    const picture = container.querySelector("picture");
    expect(picture).not.toBeNull();

    const source = picture?.querySelector("source");
    expect(source?.getAttribute("media")).toBe("(min-width: 768px)");
    expect(source?.getAttribute("srcset")).toMatch(/kilian-logo-345x80\.webp/);

    const image = screen.getByRole("img", { name: "kilian" });
    expect(image.getAttribute("src")).toMatch(/kilian-icon-64\.webp/);
    expect(image.getAttribute("width")).toBe("32");
    expect(image.getAttribute("height")).toBe("32");
  });

  it("shows the text kilian in the same fixed-size box when the image fails to load", () => {
    const { container } = render(<Logo />);
    const box = container.firstElementChild;
    const image = screen.getByRole("img", { name: "kilian" });

    fireEvent.error(image);

    expect(screen.queryByRole("img", { name: "kilian" })).toBeNull();
    expect(screen.getByText("kilian")).toBeTruthy();
    expect(container.firstElementChild).toBe(box);
    expect(container.firstElementChild?.getAttribute("data-state")).toBe("fallback");
  });
});
