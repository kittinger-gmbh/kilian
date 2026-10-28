import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import type { CurrentUser } from "../../src/session/sessionContext";
import { renderApp, setViewport } from "./shellTestUtils";

const VERSION = "Version 1.2.3";
const noRole: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: null,
  permissions: [],
};
const user: CurrentUser = { ...noRole, role: "User", permissions: ["sections.start.view"] };

describe("version on desktop", () => {
  beforeEach(() => setViewport(false));

  it("is in the contentinfo footer", () => {
    renderApp("/start");
    expect(within(screen.getByRole("contentinfo")).getByText(VERSION)).toBeTruthy();
  });

  it.each(["/does-not-exist", "/admin"])("appears exactly once on %s (corner only)", (path) => {
    renderApp(path, user);
    expect(screen.getAllByText(VERSION)).toHaveLength(1);
  });
});

describe("version on phone", () => {
  beforeEach(() => setViewport(true));

  it("is not in the page, only in the opened menu below Abmelden", async () => {
    renderApp("/start");
    expect(screen.queryByRole("contentinfo")).toBeNull();
    expect(screen.queryByText(VERSION)).toBeNull();

    await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
    const dialog = screen.getByRole("dialog", { name: "Menü" });
    const version = within(dialog).getByText(VERSION);
    const signOut = within(dialog).getByRole("button", { name: "Abmelden" });
    expect(
      signOut.compareDocumentPosition(version) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
  });

  it.each(["/does-not-exist", "/admin"])("appears once inline on %s", (path) => {
    renderApp(path, user);
    expect(screen.getAllByText(VERSION)).toHaveLength(1);
  });
});

describe("account not enabled", () => {
  it.each([false, true])("shows the version inline (phone: %s)", (phone) => {
    setViewport(phone);
    renderApp("/start", noRole);
    expect(screen.getByText("Konto nicht freigeschaltet")).toBeTruthy();
    expect(screen.getAllByText(VERSION)).toHaveLength(1);
  });
});
