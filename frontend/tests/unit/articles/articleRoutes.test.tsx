import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { renderApp, setViewport } from "../shellTestUtils";

const base = { id: "00000000-0000-0000-0000-000000000001", displayName: "Erika Muster" };
const ARTICLE_ID = "0195f6a0-0000-7000-8000-000000000001";

/** A User as the backend grants it (research R1): articles view and edit, no delete. */
const articleUser: CurrentUser = {
  ...base,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "articles.edit",
  ] as CurrentUser["permissions"],
};

/** A User who may only read articles. */
const viewOnlyUser: CurrentUser = {
  ...base,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

const sidebar = () => screen.getByRole("complementary", { name: "Aktionen" });

function sidebarLinks() {
  return within(sidebar())
    .getAllByRole("link")
    .map((link) => link.textContent);
}

describe("article routes for a User", () => {
  beforeEach(() => setViewport(false));

  it("shows the header tab Artikelverwaltung to a User", () => {
    renderApp("/start", articleUser);
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Start", "Artikelverwaltung"]);
  });

  it("redirects /artikelverwaltung to /artikelverwaltung/artikel with replace", () => {
    const router = renderApp("/artikelverwaltung", articleUser);
    expect(router.state.location.pathname).toBe("/artikelverwaltung/artikel");
    expect(router.state.historyAction).toBe("REPLACE");
  });

  it("lists Artikelliste, Neuer Artikel and Erweiterte Suche in the sidebar in this order", () => {
    renderApp("/artikelverwaltung/artikel", articleUser);
    expect(sidebarLinks()).toEqual(["Artikelliste", "Neuer Artikel", "Erweiterte Suche"]);
  });

  it("hides Neuer Artikel without articles.edit", () => {
    renderApp("/artikelverwaltung/artikel", viewOnlyUser);
    expect(sidebarLinks()).toEqual(["Artikelliste", "Erweiterte Suche"]);
  });

  it.each([
    [`/artikelverwaltung/artikel/${ARTICLE_ID}`],
    [`/artikelverwaltung/artikel/${ARTICLE_ID}/bearbeiten`],
  ])("marks Artikelliste as current on %s", (path) => {
    renderApp(path, articleUser);
    const link = within(sidebar()).getByRole("link", { name: "Artikelliste" });
    expect(link.getAttribute("aria-current")).toBe("page");
    expect(
      within(sidebar()).getByRole("link", { name: "Neuer Artikel" }).getAttribute("aria-current"),
    ).toBeNull();
  });

  it("marks Neuer Artikel as current, and only it, on the create form", () => {
    renderApp("/artikelverwaltung/artikel/neu", articleUser);
    expect(
      within(sidebar()).getByRole("link", { name: "Neuer Artikel" }).getAttribute("aria-current"),
    ).toBe("page");
    expect(
      within(sidebar()).getByRole("link", { name: "Artikelliste" }).getAttribute("aria-current"),
    ).toBeNull();
  });

  it("lists the three article entries as sub-entries in the phone menu", async () => {
    setViewport(true);
    renderApp("/artikelverwaltung/artikel", articleUser);
    await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Start", "Artikelverwaltung", "Artikelliste", "Neuer Artikel", "Erweiterte Suche"]);
  });

  it("has no accessibility violations on the article list", async () => {
    renderApp("/artikelverwaltung/artikel", articleUser);
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
