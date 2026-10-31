import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { Pagination } from "../../../src/sections/articles/Pagination";

function renderPagination(page: number, pageCount: number) {
  const onPageChange = vi.fn();
  const view = render(<Pagination page={page} pageCount={pageCount} onPageChange={onPageChange} />);
  return { ...view, onPageChange };
}

function navigation() {
  return screen.getByRole("navigation", { name: "Seitennavigation" });
}

function button(name: string): HTMLButtonElement {
  return screen.getByRole("button", { name }) as HTMLButtonElement;
}

function pageNumbers() {
  return within(navigation())
    .getAllByRole("listitem")
    .map((item) => item.textContent)
    .filter((label) => label !== "Zurück" && label !== "Weiter");
}

describe("Pagination", () => {
  it("is hidden for a single page", () => {
    const { container } = renderPagination(1, 1);
    expect(container.innerHTML).toBe("");
  });

  it("disables Zurück on the first page", () => {
    renderPagination(1, 3);
    expect(button("Zurück").disabled).toBe(true);
    expect(button("Weiter").disabled).toBe(false);
  });

  it("disables Weiter on the last page", () => {
    renderPagination(3, 3);
    expect(button("Weiter").disabled).toBe(true);
    expect(button("Zurück").disabled).toBe(false);
  });

  it("shows every page when there are few", () => {
    renderPagination(2, 4);
    expect(pageNumbers()).toEqual(["1", "2", "3", "4"]);
  });

  it("shows the first, the last and the neighbours of the current page, with gaps", () => {
    renderPagination(5, 10);
    expect(pageNumbers()).toEqual(["1", "…", "4", "5", "6", "…", "10"]);
  });

  it("shows a single page instead of a gap that would hide only that page", () => {
    renderPagination(1, 4);
    expect(pageNumbers()).toEqual(["1", "2", "3", "4"]);
  });

  it("marks the current page with aria-current", () => {
    renderPagination(5, 10);
    expect(button("5").getAttribute("aria-current")).toBe("page");
    expect(button("4").getAttribute("aria-current")).toBeNull();
  });

  it("reports the page chosen by a click or by Weiter", async () => {
    const user = userEvent.setup();
    const { onPageChange } = renderPagination(5, 10);
    await user.click(button("10"));
    await user.click(button("Weiter"));
    expect(onPageChange.mock.calls).toEqual([[10], [6]]);
  });

  it("is operable with the keyboard", async () => {
    const user = userEvent.setup();
    const { onPageChange } = renderPagination(1, 3);
    // Zurück is disabled on the first page, so the first Tab stop is page 1.
    await user.tab();
    expect(document.activeElement).toBe(button("1"));
    await user.tab();
    expect(document.activeElement).toBe(button("2"));
    await user.keyboard("{Enter}");
    expect(onPageChange).toHaveBeenCalledWith(2);
  });

  it("gives every target at least 44 x 44 px", () => {
    // jsdom has no layout: the minimum sizes are declared in the CSS module.
    const css = readFileSync(
      resolve(import.meta.dirname, "../../../src/sections/articles/Pagination.module.css"),
      "utf8",
    );
    expect(css).toMatch(/min-width:\s*2\.75rem/);
    expect(css).toMatch(/min-height:\s*2\.75rem/);
  });

  it("has no accessibility violations", async () => {
    const { container } = renderPagination(5, 10);
    expect((await axe(container)).violations).toEqual([]);
  });
});
