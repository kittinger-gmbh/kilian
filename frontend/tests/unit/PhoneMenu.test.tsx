import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { logoutRedirect, renderApp, setViewport } from "./shellTestUtils";

beforeEach(() => setViewport(true));
afterEach(() => vi.restoreAllMocks());

const opener = () => screen.getByRole("button", { name: "Menü öffnen" });

describe("phone burger menu", () => {
  it("opens a modal dialog and closes with the close button, returning focus", async () => {
    const user = userEvent.setup();
    renderApp("/start");
    expect(opener().getAttribute("aria-expanded")).toBe("false");

    await user.click(opener());
    const dialog = screen.getByRole("dialog", { name: "Menü" });
    expect(dialog.tagName).toBe("DIALOG");
    expect(dialog.hasAttribute("open")).toBe(true);
    expect(opener().getAttribute("aria-expanded")).toBe("true");

    await user.click(screen.getByRole("button", { name: "Menü schließen" }));
    expect(dialog.hasAttribute("open")).toBe(false);
    expect(document.activeElement).toBe(opener());
  });

  it("closes with Esc and returns focus to the burger", async () => {
    const user = userEvent.setup();
    renderApp("/start");
    await user.click(opener());
    await user.keyboard("{Escape}");
    expect(document.querySelector("dialog")!.hasAttribute("open")).toBe(false);
    expect(document.activeElement).toBe(opener());
  });

  it("traps focus inside the dialog", async () => {
    const user = userEvent.setup();
    renderApp("/start");
    await user.click(opener());
    const dialog = screen.getByRole("dialog", { name: "Menü" });
    const close = screen.getByRole("button", { name: "Menü schließen" });
    const signOut = within(dialog).getByRole("button", { name: "Abmelden" });

    signOut.focus();
    await user.tab();
    expect(document.activeElement).toBe(close);
    await user.tab({ shift: true });
    expect(document.activeElement).toBe(signOut);
  });

  it("lists the sections in one Hauptmenü nav, marks the current one and navigates and closes", async () => {
    const user = userEvent.setup();
    const router = renderApp("/start");
    await user.click(opener());

    const navs = screen.getAllByRole("navigation", { name: "Hauptmenü" });
    expect(navs).toHaveLength(1);
    const links = within(navs[0]!).getAllByRole("link");
    expect(links.map((l) => l.textContent)).toEqual([
      "Start",
      "Kassa",
      "Artikelverwaltung",
      "Admin",
    ]);
    expect(links[0]!.getAttribute("aria-current")).toBe("page");

    await user.click(links[2]!);
    expect(router.state.location.pathname).toBe("/artikelverwaltung/artikel");
    expect(document.querySelector("dialog")!.hasAttribute("open")).toBe(false);
    expect(screen.getByRole("banner").textContent).toContain("Artikelliste");
    expect(screen.queryByRole("navigation", { name: "Hauptmenü" })).toBeNull();
  });

  it("puts the user menu last in the panel and signs out", async () => {
    const user = userEvent.setup();
    renderApp("/start");
    await user.click(opener());
    const dialog = screen.getByRole("dialog", { name: "Menü" });

    const nav = within(dialog).getByRole("navigation", { name: "Hauptmenü" });
    const name = within(dialog).getByText("Angemeldet als Erika Muster");
    expect(nav.compareDocumentPosition(name) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();

    await user.click(within(dialog).getByRole("button", { name: "Abmelden" }));
    expect(logoutRedirect).toHaveBeenCalledOnce();
  });
});
