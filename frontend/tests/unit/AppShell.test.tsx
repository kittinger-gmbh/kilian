import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../src/session/sessionContext";
import { renderApp, setViewport } from "./shellTestUtils";

const cashier = {
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.pos.view",
    "pos.sell",
    "registers.view",
  ] as CurrentUser["permissions"],
} satisfies Partial<CurrentUser>;

beforeEach(() => setViewport(false));
afterEach(() => vi.restoreAllMocks());

describe("AppShell", () => {
  it("has logo, main navigation, user menu, a skip link and a main landmark", () => {
    renderApp("/start");
    const header = screen.getByRole("banner");
    expect(header.querySelector("img[alt='KILIAN']")).not.toBeNull();
    expect(screen.getByRole("navigation", { name: "Hauptmenü" })).toBeTruthy();
    expect(screen.getByText("Angemeldet als Erika Muster")).toBeTruthy();
    expect(screen.getByRole("complementary", { name: "Aktionen" })).toBeTruthy();
    const main = screen.getByRole("main");
    const skip = screen.getByRole("link", { name: "Zum Inhalt springen" });
    expect(skip.getAttribute("href")).toBe(`#${main.id}`);
    expect(main.id).not.toBe("");
  });

  it("keeps the header and the sidebar outside the main scroll container", () => {
    renderApp("/start");
    const header = screen.getByRole("banner");
    const aside = screen.getByRole("complementary", { name: "Aktionen" });
    const main = screen.getByRole("main");
    // Only <main> scrolls (CSS), so the header and the sidebar must not be inside it.
    expect(main.contains(header)).toBe(false);
    expect(main.contains(aside)).toBe(false);
    expect(aside.parentElement).toBe(main.parentElement);
  });

  it("shows only one Hauptmenü navigation and no burger on desktop", () => {
    renderApp("/start");
    expect(screen.getAllByRole("navigation", { name: "Hauptmenü" })).toHaveLength(1);
    expect(screen.queryByRole("button", { name: "Menü öffnen" })).toBeNull();
  });

  it("shows the current page name and a burger instead of the tabs on the phone", () => {
    setViewport(true);
    renderApp("/artikel");
    const header = screen.getByRole("banner");
    expect(header.textContent).toContain("Artikelliste");
    expect(screen.queryByRole("navigation", { name: "Hauptmenü" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Benutzermenü" })).toBeNull();
    expect(screen.getByRole("button", { name: "Menü öffnen" })).toBeTruthy();
  });

  it("redirects / to /start and greets the user by name", () => {
    const router = renderApp("/");
    expect(router.state.location.pathname).toBe("/start");
    expect(screen.getByRole("heading", { name: "Willkommen, Erika Muster!" })).toBeTruthy();
  });

  it.each([
    ["/start", "Start"],
    ["/artikel", "Artikelliste"],
    ["/admin", "Admin"],
    ["/gibt-es-nicht", "Seite nicht gefunden"],
  ])("sets the document title for %s", (path, section) => {
    renderApp(path);
    expect(document.title).toBe(`${section} – KILIAN`);
  });

  it("shows the not-found page with a link back to Start", async () => {
    const router = renderApp("/gibt-es-nicht");
    expect(screen.getByRole("heading", { name: "Seite nicht gefunden" })).toBeTruthy();
    await userEvent.click(screen.getByRole("link", { name: "Zur Startseite" }));
    expect(router.state.location.pathname).toBe("/start");
  });

  it("makes no network request when switching tabs", async () => {
    const fetchSpy = vi.spyOn(globalThis, "fetch");
    const router = renderApp("/start");
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    await userEvent.click(nav.querySelector("a[href='/artikel']")!);
    expect(router.state.location.pathname).toBe("/artikel");
    await userEvent.click(nav.querySelector("a[href='/start']")!);
    expect(router.state.location.pathname).toBe("/start");
    // /admin is left out on purpose: its index tiles load their counts.
    expect(fetchSpy).not.toHaveBeenCalled();
  });

  describe("Kassa sidebar (T010)", () => {
    it("lists the register entries inside a register, with the register id in the links", () => {
      renderApp("/kassa/5", cashier);
      const aside = screen.getByRole("complementary", { name: "Aktionen" });
      expect(
        within(aside)
          .getAllByRole("link")
          .map((link) => [link.textContent, link.getAttribute("href")]),
      ).toEqual([
        ["Verkauf", "/kassa/5"],
        ["Tagesabschlüsse", "/kassa/5/tagesabschluesse"],
        ["Tagesabschluss", "/kassa/5/tagesabschluss"],
        ["Kasse wechseln", "/kassa"],
      ]);
    });

    it("asks the selection for Kasse wechseln, so it does not reopen the last register", async () => {
      const router = renderApp("/kassa/5", cashier);
      const aside = screen.getByRole("complementary", { name: "Aktionen" });
      await userEvent.click(within(aside).getByRole("link", { name: "Kasse wechseln" }));
      expect(router.state.location.pathname).toBe("/kassa");
      expect(router.state.location.state).toEqual({ chooseRegister: true });
    });

    it("shows no register entries on the selection page", () => {
      renderApp("/kassa", cashier);
      const aside = screen.getByRole("complementary", { name: "Aktionen" });
      expect(within(aside).queryAllByRole("link")).toHaveLength(0);
    });

    it("hides the Kassa links without pos.sell", () => {
      renderApp("/kassa/5", {
        ...cashier,
        permissions: ["sections.start.view", "sections.pos.view"] as CurrentUser["permissions"],
      });
      expect(screen.queryByRole("link", { name: "Verkauf" })).toBeNull();
    });
  });

  describe("Admin sidebar", () => {
    it("lists the Lieferanten link, current on its route, with the Admin tab current too", () => {
      renderApp("/admin/lieferanten");
      const aside = screen.getByRole("complementary", { name: "Aktionen" });
      const link = within(aside).getByRole("link", { name: "Lieferanten" });
      expect(link.getAttribute("href")).toBe("/admin/lieferanten");
      expect(link.getAttribute("aria-current")).toBe("page");
      const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
      expect(within(nav).getByRole("link", { name: "Admin" }).getAttribute("aria-current")).toBe(
        "page",
      );
    });

    it("shows the link on /admin without marking it current", () => {
      renderApp("/admin");
      const aside = screen.getByRole("complementary", { name: "Aktionen" });
      const link = within(aside).getByRole("link", { name: "Lieferanten" });
      expect(link.getAttribute("aria-current")).toBeNull();
    });

    it("hides the link without vendors.manage and in other sections", () => {
      renderApp("/admin", { permissions: ["sections.start.view", "sections.admin.view"] });
      expect(screen.queryByRole("link", { name: "Lieferanten" })).toBeNull();
    });

    it("has no sidebar links in the other sections", () => {
      renderApp("/start");
      expect(screen.queryByRole("link", { name: "Lieferanten" })).toBeNull();
    });

    it("offers the link as a sub-entry of Admin in the burger menu and closes it on navigation", async () => {
      setViewport(true);
      renderApp("/admin");
      expect(screen.queryByRole("button", { name: "Aktionen anzeigen" })).toBeNull();
      await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
      const dialog = screen.getByRole("dialog", { name: "Menü" });
      await userEvent.click(within(dialog).getByRole("link", { name: "Lieferanten" }));
      expect(dialog.hasAttribute("open")).toBe(false);
    });

    it("shows no sub-entries in the burger menu for other sections", async () => {
      setViewport(true);
      renderApp("/start");
      await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
      expect(screen.queryByRole("link", { name: "Lieferanten" })).toBeNull();
    });
  });
});
