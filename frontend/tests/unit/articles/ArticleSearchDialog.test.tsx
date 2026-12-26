// Red until T043 (dialog) is implemented: frontend/src/sections/articles/ArticleSearchDialog.tsx does not exist yet.
// Contract (specs/007-inventur/contracts/ui-routes.md "Advanced search dialog"; research R12; T039, T043).
//
// API the implementer provides (named export `ArticleSearchDialog`, frontend/src/sections/articles/ArticleSearchDialog.tsx):
//   ArticleSearchDialogProps {
//     initial?: { name?: string; ean?: string };  // prefilled drafts; the search runs only after "Suchen"
//     onPick(article: Article): void;             // "Auswählen" of a row, or Enter on a focused row
//     onClose(): void;                            // "Abbrechen" and Escape
//   }
// The parent mounts the dialog only while it is open (it calls showModal on mount). Title "Artikel suchen", wide.
// The criteria form is ArticleSearchForm and the result is ArticleSearchResults (both shared with the search page);
// the dialog keeps its state in memory (research R12), so the page's URL state is not touched.

import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { MemoryRouter } from "react-router";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { ArticleSearchDialog } from "../../../src/sections/articles/ArticleSearchDialog";
import type { Article } from "../../../src/sections/articles/types";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";

const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const viewer: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};
const auth = {
  client: {
    acquireTokenSilent: () => Promise.resolve({ accessToken: "tok" }),
  } as unknown as AuthClient,
  account,
  scopes: [],
  onSessionExpired: () => {},
};

const article = (n: number, name: string): Article => ({
  id: `0195f6a0-0000-7000-8000-${String(n).padStart(12, "0")}`,
  name,
  manufacturerNumber: null,
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 9.9,
  isActive: true,
  stockTotal: 0,
  customerDiscountEligible: true,
  isCommission: false,
  etag: '"1"',
});

const ROW_1 = article(1, "Stumpenkerze rot");
const ROW_2 = article(2, "Altkerze rot");

const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v1"',
  },
];
const categories = [
  {
    id: KERZEN,
    name: "Kerzen",
    displayName: "Kerzen",
    parentId: null,
    proceedsAccount: {
      id: "00000000-0000-0000-0000-0000000000b1",
      accountNumber: 4020,
      name: "Erlöse",
      isActive: true,
    },
    isActive: true,
    isLeaf: true,
    subcategoryCount: 0,
    activeArticleCount: 0,
    etag: '"c1"',
  },
];

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const fetchMock = vi.fn();
const searches = () =>
  fetchMock.mock.calls
    .map(([url]) => String(url))
    .filter((url) => url.startsWith("/api/articles?"));

/** Fake server: reference lists, locations, and the search answering with both rows. */
function serve() {
  fetchMock.mockImplementation((url: string) => {
    const { pathname } = new URL(url, "http://localhost");
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/stock-locations") return Promise.resolve(json(200, []));
    if (pathname === "/api/articles")
      return Promise.resolve(
        json(200, {
          items: [ROW_1, ROW_2],
          page: 1,
          pageSize: 50,
          pageCount: 1,
          matchCount: 2,
          totalCount: 2,
        }),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

let onPick: Mock<(article: Article) => void>;
let onClose: Mock<() => void>;

function renderDialog(initial?: { name?: string; ean?: string }) {
  return render(
    <AuthContext.Provider value={auth}>
      <SessionContext.Provider value={{ user: viewer, reload: async () => {} }}>
        <MemoryRouter initialEntries={["/artikel"]}>
          <ArticleSearchDialog initial={initial} onPick={onPick} onClose={onClose} />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const dialog = () => screen.getByRole("dialog", { name: "Artikel suchen" });
const nameField = () => screen.getByRole("textbox", { name: "Name enthält" });
const submit = () => screen.getByRole("button", { name: "Suchen" });
const pickButtons = () => screen.getAllByRole("button", { name: "Auswählen" });

beforeEach(() => {
  setViewport(false);
  onPick = vi.fn<(article: Article) => void>();
  onClose = vi.fn<() => void>();
  vi.stubGlobal("fetch", fetchMock);
  serve();
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Article search dialog", () => {
  it("is a wide dialog titled Artikel suchen with the criteria of the search", async () => {
    renderDialog({ name: "rot" });
    expect(dialog()).toBeTruthy();
    expect(nameField()).toHaveProperty("value", "rot");
    expect(screen.getByRole("button", { name: "Suchen" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Zurücksetzen" })).toBeTruthy();
    // Nothing is sent before "Suchen".
    expect(searches()).toEqual([]);
  });

  it("shows the results of the submitted criteria with Auswählen per row", async () => {
    const user = userEvent.setup();
    renderDialog({ name: "rot" });
    await user.click(submit());

    expect(await screen.findByText("2 Artikel gefunden")).toBeTruthy();
    expect(searches()).toEqual([expect.stringContaining("name=rot")]);
    expect(pickButtons()).toHaveLength(2);
    expect(within(dialog()).getByRole("row", { name: /Stumpenkerze rot/ })).toBeTruthy();
    expect(within(dialog()).getByRole("row", { name: /Altkerze rot/ })).toBeTruthy();
  });

  it("moves the focus to the result heading after Suchen", async () => {
    const user = userEvent.setup();
    renderDialog({ name: "rot" });
    await user.click(submit());
    await screen.findByText("2 Artikel gefunden");
    await waitFor(() =>
      expect(screen.getByRole("heading", { level: 2, name: "Ergebnis" })).toBe(
        document.activeElement,
      ),
    );
  });

  it("picks the row whose Auswählen is pressed", async () => {
    const user = userEvent.setup();
    renderDialog({ name: "rot" });
    await user.click(submit());
    await screen.findByText("2 Artikel gefunden");
    await user.click(pickButtons()[1]!);
    expect(onPick).toHaveBeenCalledTimes(1);
    expect(onPick).toHaveBeenCalledWith(
      expect.objectContaining({ id: ROW_2.id, name: "Altkerze rot" }),
    );
  });

  it("picks a focused row with Enter", async () => {
    const user = userEvent.setup();
    renderDialog({ name: "rot" });
    await user.click(submit());
    await screen.findByText("2 Artikel gefunden");
    const row = within(dialog()).getByRole("row", { name: /Stumpenkerze rot/ });
    row.focus();
    await user.keyboard("{Enter}");
    expect(onPick).toHaveBeenCalledTimes(1);
    expect(onPick).toHaveBeenCalledWith(expect.objectContaining({ id: ROW_1.id }));
  });

  it("closes with Escape and with Abbrechen, picking nothing", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledTimes(1);
    await user.click(screen.getByRole("button", { name: "Abbrechen" }));
    expect(onClose).toHaveBeenCalledTimes(2);
    expect(onPick).not.toHaveBeenCalled();
  });

  it("has no axe violations with results", async () => {
    const user = userEvent.setup();
    renderDialog({ name: "rot" });
    await user.click(submit());
    await screen.findByText("2 Artikel gefunden");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
