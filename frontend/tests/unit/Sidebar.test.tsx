import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { Sidebar } from "../../src/shell/Sidebar";

// jsdom has neither matchMedia nor HTMLDialogElement.showModal/close; provide minimal versions.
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

beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function showModal(this: HTMLDialogElement) {
    this.setAttribute("open", "");
  };
  HTMLDialogElement.prototype.close = function close(this: HTMLDialogElement) {
    if (this.hasAttribute("open")) {
      this.removeAttribute("open");
      this.dispatchEvent(new Event("close"));
    }
  };
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe("Sidebar on desktop", () => {
  it("renders an empty complementary landmark labelled Aktionen", () => {
    setViewport(false);
    render(<Sidebar />);
    const aside = screen.getByRole("complementary", { name: "Aktionen" });
    expect(aside.textContent).toBe("");
    expect(screen.queryByRole("button", { name: "Aktionen anzeigen" })).toBeNull();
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
  it("hides the button when there are no actions", () => {
    setViewport(true);
    render(<Sidebar />);
    expect(screen.queryByRole("button", { name: "Aktionen anzeigen" })).toBeNull();
  });

  it("opens a modal dialog, closes with the close button and Esc, and returns focus", async () => {
    setViewport(true);
    const user = userEvent.setup();
    render(
      <Sidebar>
        <a href="/x">Neu</a>
      </Sidebar>,
    );
    const opener = screen.getByRole("button", { name: "Aktionen anzeigen" });
    expect(opener.getAttribute("aria-expanded")).toBe("false");

    await user.click(opener);
    expect(opener.getAttribute("aria-expanded")).toBe("true");
    const dialog = screen.getByRole("dialog", { name: "Aktionen" });
    expect(dialog.tagName).toBe("DIALOG");
    expect(dialog.hasAttribute("open")).toBe(true);

    await user.click(screen.getByRole("button", { name: "Aktionen schließen" }));
    expect(dialog.hasAttribute("open")).toBe(false);
    expect(opener.getAttribute("aria-expanded")).toBe("false");
    expect(document.activeElement).toBe(opener);

    await user.click(opener);
    expect(opener.getAttribute("aria-expanded")).toBe("true");
    await user.keyboard("{Escape}");
    expect(opener.getAttribute("aria-expanded")).toBe("false");
    expect(document.activeElement).toBe(opener);
  });

  it("traps focus inside the open dialog", async () => {
    setViewport(true);
    const user = userEvent.setup();
    render(
      <Sidebar>
        <a href="/x">Neu</a>
      </Sidebar>,
    );
    await user.click(screen.getByRole("button", { name: "Aktionen anzeigen" }));
    const dialog = screen.getByRole("dialog", { name: "Aktionen" });
    const close = screen.getByRole("button", { name: "Aktionen schließen" });
    const link = screen.getByRole("link", { name: "Neu" });

    close.focus();
    await user.tab();
    expect(document.activeElement).toBe(link);
    await user.tab();
    expect(dialog.contains(document.activeElement)).toBe(true);
    expect(document.activeElement).toBe(close);
    await user.tab({ shift: true });
    expect(document.activeElement).toBe(link);
  });
});
