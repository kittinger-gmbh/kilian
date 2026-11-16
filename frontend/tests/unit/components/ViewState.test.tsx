import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { ViewState } from "../../../src/components/ViewState";
import { SearchIcon } from "../../../src/components/Icons";

describe("ViewState loading", () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it("shows the default text at once and the skeleton only after 300 ms", () => {
    const { container } = render(<ViewState kind="loading" />);

    expect(screen.getByText(t("loading"))).toBeTruthy();
    expect(container.querySelector('[aria-hidden="true"]')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(299);
    });
    expect(container.querySelector('[aria-hidden="true"]')).toBeNull();

    act(() => {
      vi.advanceTimersByTime(1);
    });
    const skeleton = container.querySelector('[aria-hidden="true"]');
    expect(skeleton).not.toBeNull();
    expect(skeleton?.children).toHaveLength(3);
    expect(screen.getByText(t("loading"))).toBeTruthy();
  });

  it("uses the given text and number of lines, and a status role only when asked", () => {
    const { container } = render(<ViewState kind="loading" text="Lade Artikel" lines={5} status />);
    act(() => {
      vi.advanceTimersByTime(300);
    });

    expect(screen.getByRole("status").textContent).toContain("Lade Artikel");
    expect(container.querySelector('[aria-hidden="true"]')?.children).toHaveLength(5);
  });

  it("has no role without the status prop", () => {
    render(<ViewState kind="loading" />);
    expect(screen.queryByRole("status")).toBeNull();
  });

  it("clears the timer on unmount", () => {
    const { unmount } = render(<ViewState kind="loading" />);
    unmount();
    expect(vi.getTimerCount()).toBe(0);
  });
});

describe("ViewState empty and noMatch", () => {
  it("shows the text, the icon and the action", () => {
    const { container } = render(
      <ViewState
        kind="empty"
        text="Noch nichts da"
        icon={SearchIcon}
        action={<button type="button">Anlegen</button>}
      />,
    );

    expect(screen.getByText("Noch nichts da")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Anlegen" })).toBeTruthy();
    expect(container.querySelector("svg")).not.toBeNull();
  });

  it("works without icon and action", () => {
    const { container } = render(<ViewState kind="noMatch" text="Keine Treffer" />);

    expect(screen.getByText("Keine Treffer")).toBeTruthy();
    expect(container.querySelector("svg")).toBeNull();
  });

  it("has no accessibility violations", async () => {
    const { container } = render(
      <ViewState kind="noMatch" text="Keine Treffer" icon={SearchIcon} />,
    );
    expect((await axe(container)).violations).toEqual([]);
  });
});

describe("ViewState error", () => {
  it("shows the text and calls onRetry from the default retry button", async () => {
    const onRetry = vi.fn();
    render(<ViewState kind="error" text="Das ging schief" onRetry={onRetry} />);

    expect(screen.getByText("Das ging schief")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: t("error.retry") }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it("uses a custom retry label and has no button without onRetry", () => {
    const { rerender } = render(
      <ViewState kind="error" text="Fehler" onRetry={() => {}} retryLabel="Nochmal" />,
    );
    expect(screen.getByRole("button", { name: "Nochmal" })).toBeTruthy();

    rerender(<ViewState kind="error" text="Fehler" />);
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("renders role=alert only when asked", () => {
    const { rerender } = render(<ViewState kind="error" text="Fehler" />);
    expect(screen.queryByRole("alert")).toBeNull();

    rerender(<ViewState kind="error" text="Fehler" alert />);
    expect(screen.getByRole("alert").textContent).toContain("Fehler");
  });

  it("has no accessibility violations", async () => {
    const { container } = render(<ViewState kind="error" text="Fehler" alert onRetry={() => {}} />);
    expect((await axe(container)).violations).toEqual([]);
  });
});
