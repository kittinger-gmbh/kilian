import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import {
  STATUS_AUTO_DISMISS_MS,
  StatusBar,
  type StatusMessage,
} from "../../../src/components/StatusBar";

// Contract: the bar always renders a polite `role="status"` and an assertive `role="alert"` region
// (empty when idle). Successes go to status and disappear after STATUS_AUTO_DISMISS_MS; warnings
// and errors go to alert and stay until the close button (accessible name `common.statusBar.close`)
// is used or they are replaced.

function Harness({ initial }: { initial: StatusMessage | null }) {
  const [message, setMessage] = useState<StatusMessage | null>(initial);
  return (
    <>
      <button type="button" onClick={() => setMessage({ tone: "success", text: "Zweite Meldung" })}>
        next
      </button>
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </>
  );
}

describe("StatusBar", () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it("keeps both live regions in the DOM while idle", () => {
    render(<Harness initial={null} />);
    expect(screen.getByRole("status").textContent).toBe("");
    expect(screen.getByRole("alert").textContent).toBe("");
    expect(screen.queryByRole("button", { name: t("common.statusBar.close") })).toBeNull();
  });

  it("announces successes politely in role=status", () => {
    render(<Harness initial={{ tone: "success", text: "Gespeichert" }} />);
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");
    expect(screen.getByRole("alert").textContent).toBe("");
  });

  it("announces errors and warnings assertively in role=alert", () => {
    const { unmount } = render(<Harness initial={{ tone: "error", text: "Fehlgeschlagen" }} />);
    expect(screen.getByRole("alert").textContent).toContain("Fehlgeschlagen");
    expect(screen.getByRole("status").textContent).toBe("");
    unmount();

    render(<Harness initial={{ tone: "warning", text: "Konflikt" }} />);
    expect(screen.getByRole("alert").textContent).toContain("Konflikt");
  });

  it("dismisses a success automatically after the timeout", () => {
    render(<Harness initial={{ tone: "success", text: "Gespeichert" }} />);

    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS - 1);
    });
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(screen.getByRole("status").textContent).toBe("");
  });

  it("keeps an error until it is dismissed", async () => {
    render(<Harness initial={{ tone: "error", text: "Fehlgeschlagen" }} />);

    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS * 10);
    });
    expect(screen.getByRole("alert").textContent).toContain("Fehlgeschlagen");

    await userEvent.click(screen.getByRole("button", { name: t("common.statusBar.close") }));
    expect(screen.getByRole("alert").textContent).toBe("");
  });

  it("closes a success with the close button", async () => {
    render(<Harness initial={{ tone: "success", text: "Gespeichert" }} />);
    await userEvent.click(screen.getByRole("button", { name: t("common.statusBar.close") }));
    expect(screen.getByRole("status").textContent).toBe("");
  });

  it("restarts the timer when a new message replaces the old one", async () => {
    render(<Harness initial={{ tone: "success", text: "Erste Meldung" }} />);
    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS - 1000);
    });

    await userEvent.click(screen.getByRole("button", { name: "next" }));
    expect(screen.getByRole("status").textContent).toContain("Zweite Meldung");

    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS - 1000);
    });
    expect(screen.getByRole("status").textContent).toContain("Zweite Meldung");
    act(() => {
      vi.advanceTimersByTime(1000);
    });
    expect(screen.getByRole("status").textContent).toBe("");
  });

  it("waits while the pointer is over a success and restarts the timer when it leaves", async () => {
    render(<Harness initial={{ tone: "success", text: "Gespeichert" }} />);
    const text = screen.getByText("Gespeichert");

    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS - 1000);
    });
    await userEvent.hover(text);
    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS * 3);
    });
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");

    await userEvent.unhover(text);
    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS - 500);
    });
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");
    act(() => {
      vi.advanceTimersByTime(500);
    });
    expect(screen.getByRole("status").textContent).toBe("");
  });

  it("waits while the focus is inside a success and restarts when it has left", async () => {
    render(<Harness initial={{ tone: "success", text: "Gespeichert" }} />);
    const close = screen.getByRole("button", { name: t("common.statusBar.close") });

    act(() => {
      close.focus();
    });
    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS * 3);
    });
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");

    act(() => {
      close.blur();
    });
    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS - 1);
    });
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");
    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(screen.getByRole("status").textContent).toBe("");
  });

  it("keeps waiting while only one of pointer and focus has left", async () => {
    render(<Harness initial={{ tone: "success", text: "Gespeichert" }} />);
    const text = screen.getByText("Gespeichert");
    const close = screen.getByRole("button", { name: t("common.statusBar.close") });

    await userEvent.hover(text);
    act(() => {
      close.focus();
    });
    await userEvent.unhover(text);
    act(() => {
      vi.advanceTimersByTime(STATUS_AUTO_DISMISS_MS * 3);
    });
    expect(screen.getByRole("status").textContent).toContain("Gespeichert");
  });

  it("has no axe violations in any state", async () => {
    const { container, rerender } = render(
      <StatusBar message={{ tone: "success", text: "Gespeichert" }} onDismiss={() => {}} />,
    );
    expect((await axe(container)).violations).toEqual([]);
    rerender(<StatusBar message={{ tone: "error", text: "Fehler" }} onDismiss={() => {}} />);
    expect((await axe(container)).violations).toEqual([]);
    rerender(<StatusBar message={{ tone: "warning", text: "Konflikt" }} onDismiss={() => {}} />);
    expect((await axe(container)).violations).toEqual([]);
    rerender(<StatusBar message={null} onDismiss={() => {}} />);
    expect((await axe(container)).violations).toEqual([]);
  });
});
