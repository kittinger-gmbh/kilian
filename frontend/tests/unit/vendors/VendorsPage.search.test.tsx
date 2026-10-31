import { MemoryRouter } from "react-router";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import VendorsPage from "../../../src/sections/admin/vendors/VendorsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// Contract (UI refinements, T072..): a native `<input type="search">` labelled `vendors.search.label`
// (placeholder `vendors.search.placeholder`) filters the already loaded list by NAME ONLY
// (case-insensitive "contains", trimmed), combined with the show-deactivated switch. When the term is
// non-empty and nothing matches, `vendors.noResults` is shown; `vendors.onlyInactive` stays reserved
// for an empty term with the switch off. The term is component state only.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

interface Vendor {
  id: string;
  name: string;
  calculationFactor: number;
  isActive: boolean;
  etag: string;
  activeArticleCount: number;
}

const vendor = (id: string, name: string, isActive: boolean, factor = 2.5): Vendor => ({
  id,
  name,
  calculationFactor: factor,
  activeArticleCount: 0,
  isActive,
  etag: `"${id}-v1"`,
});

const fetchMock = vi.fn();

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <MemoryRouter>
          <VendorsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const searchBox = () => screen.findByRole("searchbox", { name: t("vendors.search.label") });
const switchBox = () => screen.getByRole("switch", { name: t("vendors.showInactive") });
const hasRow = (name: RegExp | string) => screen.queryByRole("row", { name }) !== null;

describe("VendorsPage: name search", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    const vendors = [
      vendor("1", "Papierhaus", true, 3.14),
      vendor("2", "Büro Müller", true, 1.5),
      vendor("3", "Alt Papier KG", false, 2.5),
      vendor("4", "Zeta GmbH", true, 2.5),
    ];
    fetchMock.mockImplementation((url: string) =>
      Promise.resolve(
        url === "/api/vendors"
          ? new Response(JSON.stringify(vendors), {
              status: 200,
              headers: { "Content-Type": "application/json" },
            })
          : new Response(null, { status: 404 }),
      ),
    );
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers a labelled search field with a placeholder, empty on mount", async () => {
    renderPage();
    const box = (await searchBox()) as HTMLInputElement;
    expect(box.type).toBe("search");
    expect(box.value).toBe("");
    expect(box.placeholder).toBe(t("vendors.search.placeholder"));
    await screen.findByRole("table");
    expect(hasRow(/Zeta GmbH/)).toBe(true);
  });

  it("filters by name, case-insensitively and anywhere in the name", async () => {
    renderPage();
    await userEvent.type(await searchBox(), "PAPIER");
    await screen.findByRole("row", { name: /Papierhaus/ });
    expect(hasRow(/Büro Müller/)).toBe(false);
    expect(hasRow(/Zeta GmbH/)).toBe(false);

    await userEvent.clear(await searchBox());
    await userEvent.type(await searchBox(), "müll");
    await screen.findByRole("row", { name: /Büro Müller/ });
    expect(hasRow(/Papierhaus/)).toBe(false);
  });

  it("trims the search term", async () => {
    renderPage();
    await userEvent.type(await searchBox(), "  zeta  ");
    await screen.findByRole("row", { name: /Zeta GmbH/ });
    expect(hasRow(/Papierhaus/)).toBe(false);
  });

  it("matches the name only, never the calculation factor", async () => {
    renderPage();
    await screen.findByRole("row", { name: /Papierhaus/ });
    // "3,14" is Papierhaus' factor as shown in the table, but not part of any name.
    await userEvent.type(await searchBox(), "3,14");

    expect(await screen.findByText(t("vendors.noResults"))).toBeTruthy();
    expect(hasRow(/Papierhaus/)).toBe(false);
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("combines with the show-deactivated switch", async () => {
    renderPage();
    await userEvent.type(await searchBox(), "papier");
    await screen.findByRole("row", { name: /Papierhaus/ });
    expect(hasRow(/Alt Papier KG/)).toBe(false);

    await userEvent.click(switchBox());
    await screen.findByRole("row", { name: /Alt Papier KG/ });
    expect(hasRow(/Papierhaus/)).toBe(true);
    expect(hasRow(/Zeta GmbH/)).toBe(false);

    await userEvent.click(switchBox());
    expect(hasRow(/Alt Papier KG/)).toBe(false);
    expect(hasRow(/Papierhaus/)).toBe(true);
  });

  it("shows noResults when the term matches nothing and removes it once the term is cleared", async () => {
    renderPage();
    await userEvent.type(await searchBox(), "gibt es nicht");

    expect(await screen.findByText(t("vendors.noResults"))).toBeTruthy();
    expect(screen.queryByText(t("vendors.onlyInactive"))).toBeNull();
    expect(screen.queryByText(t("vendors.empty"))).toBeNull();
    // The controls stay so the term can be changed.
    expect(screen.getByRole("searchbox")).toBeTruthy();
    expect(switchBox()).toBeTruthy();

    await userEvent.clear(screen.getByRole("searchbox"));
    expect(await screen.findByRole("row", { name: /Zeta GmbH/ })).toBeTruthy();
    expect(screen.queryByText(t("vendors.noResults"))).toBeNull();
  });

  it("shows noResults when only deactivated vendors match and the switch is off", async () => {
    renderPage();
    await userEvent.type(await searchBox(), "alt papier");
    expect(await screen.findByText(t("vendors.noResults"))).toBeTruthy();

    await userEvent.click(switchBox());
    expect(await screen.findByRole("row", { name: /Alt Papier KG/ })).toBeTruthy();
  });

  it("announces the result count politely while searching", async () => {
    const { container } = renderPage();
    await userEvent.type(await searchBox(), "papier");
    await screen.findByRole("row", { name: /Papierhaus/ });
    const live = container.querySelector('[aria-live="polite"]') as HTMLElement;
    expect(live.textContent).toBe(t("vendors.resultCount.one"));

    await userEvent.clear(await searchBox());
    await userEvent.type(await searchBox(), "a");
    expect(live.textContent).toBe(t("vendors.resultCount.other", { count: 2 }));
  });

  it("keeps the term in component state only", async () => {
    const first = renderPage();
    await userEvent.type(await searchBox(), "zeta");
    await screen.findByRole("row", { name: /Zeta GmbH/ });
    first.unmount();

    renderPage();
    expect(((await searchBox()) as HTMLInputElement).value).toBe("");
    await screen.findByRole("row", { name: /Papierhaus/ });
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    expect(window.location.search).toBe("");
  });

  it("renders the switch before the table and the action buttons as icon buttons", async () => {
    renderPage();
    const table = await screen.findByRole("table");
    const sw = switchBox();
    expect(sw.getAttribute("type")).toBe("checkbox");
    expect(sw.compareDocumentPosition(table) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const row = screen.getByRole("row", { name: /Zeta GmbH/ });
    expect(within(row).getAllByRole("button")).toHaveLength(3);
  });

  it("has no axe violations with a term, with no results and with the switch on", async () => {
    const { container } = renderPage();
    const box = await searchBox();
    await screen.findByRole("table");
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.type(box, "papier");
    await screen.findByRole("row", { name: /Papierhaus/ });
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(switchBox());
    await screen.findByRole("row", { name: /Alt Papier KG/ });
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.clear(box);
    await userEvent.type(box, "xyz");
    await screen.findByText(t("vendors.noResults"));
    expect((await axe(container)).violations).toEqual([]);
  });
});
