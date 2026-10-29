import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Sidebar } from "../../src/shell/Sidebar";

function setViewport(phone: boolean) {
  window.matchMedia = ((query: string) => ({
    matches: phone,
    media: query,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    onchange: null,
    dispatchEvent: () => false,
  })) as unknown as typeof window.matchMedia;
}

describe("Sidebar on desktop", () => {
  it("renders an empty complementary landmark labelled Aktionen", () => {
    setViewport(false);
    render(<Sidebar />);
    const aside = screen.getByRole("complementary", { name: "Aktionen" });
    expect(aside.textContent).toBe("");
  });

  it("renders the given actions", () => {
    setViewport(false);
    render(
      <Sidebar>
        <a href="/x">Neu</a>
      </Sidebar>,
    );
    expect(screen.getByRole("link", { name: "Neu" })).toBeTruthy();
  });
});

describe("Sidebar on phone", () => {
  it("renders nothing; the links live in the burger menu", () => {
    setViewport(true);
    const { container } = render(
      <Sidebar>
        <a href="/x">Neu</a>
      </Sidebar>,
    );
    expect(container.textContent).toBe("");
  });
});
