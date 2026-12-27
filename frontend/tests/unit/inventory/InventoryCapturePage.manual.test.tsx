// Manual mode of the capture page (ui-routes "Capture page", research R10, T044): Automatikmodus off, Enter looks the input
// up; a found article opens the count dialog, a miss the no-match dialog, "Erweiterte Suche" the search, and picking an
// article opens the count dialog again. Saving adds the entry on top of the list.

import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { MemoryRouter, Route, Routes } from "react-router";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { InventoryCapturePage } from "../../../src/sections/inventory/InventoryCapturePage";
import { playError, playSuccess } from "../../../src/components/camera/feedbackTones";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";

vi.mock("../../../src/components/camera/feedbackTones", () => ({
  playSuccess: vi.fn(),
  playError: vi.fn(),
}));

const RUN = "7d1f0c9e-3b2a-4c5d-8e9f-0a1b2c3d4e5f";
const EAN = "4006381333931";
const ARTICLE_ID = "0195f6a0-0000-7000-8000-000000000001";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";

const account = { homeAccountId: "h", localAccountId: "l", name: "Ben Nutzer" } as AccountInfo;
const counterUser: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000002",
  displayName: "Ben Nutzer",
  role: "User",
  permissions: ["sections.inventory.view", "inventory.view", "inventory.count"],
};
const auth = {
  client: {
    acquireTokenSilent: () => Promise.resolve({ accessToken: "tok" }),
    loginRedirect: () => Promise.resolve(),
  } as unknown as AuthClient,
  account,
  scopes: [],
  onSessionExpired: () => {},
};

const stamp = { at: "2026-11-07T09:00:00Z", by: "Ben Nutzer" };

const run = {
  id: RUN,
  location: { id: "s1", name: "Laden", isActive: true },
  inventoryDate: "2026-12-31",
  status: "open",
  articleCount: 0,
  inventoryValue: 0,
  etag: '"r-open-v1"',
  stichzeitpunkt: "2026-12-31T23:59:59.9999999+01:00",
  cutoffPassed: false,
  closableFrom: "2027-01-01",
  hasEntries: false,
  movement: null,
  created: stamp,
  lastChanged: stamp,
  booked: null,
};

/** The article as the lookup answers it (InventoryArticle). */
const kaffee = {
  id: ARTICLE_ID,
  name: "Kaffeebohnen",
  manufacturerNumber: "HK-7",
  vendor: { id: DEKOWELT, name: "Dekowelt", calculationFactor: 2.5 },
  categoryDisplayName: "Weihnachten | Kerzen",
  buyingPrice: 3.98,
  sellingPrice: 10,
  valuation: null,
  defaultValuation: 3.98,
  valueBasis: "buyingPrice",
  isActive: true,
  etag: '"a1"',
};

/** The article as the advanced search lists it (Article). */
const searchHit = {
  id: ARTICLE_ID,
  name: "Kaffeebohnen",
  manufacturerNumber: "HK-7",
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive: true,
  stockTotal: 0,
  etag: '"1"',
};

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

const fetchMock = vi.fn();
let revalued = 0;
let entryReads = 0;
let saved: { id: string; articleId: string; quantity: number; valuation: number }[];

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

/** Fake server: the run, the entries, the lookup (EAN and article id), the save and the advanced search. */
function serve(options: { ean: "found" | "miss"; commission?: boolean }) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const parsed = new URL(url, "http://localhost");
    const path = parsed.pathname;
    if (path === `/api/inventory-runs/${RUN}` && method === "GET") {
      return Promise.resolve(json(200, run, { ETag: run.etag }));
    }
    if (path === `/api/inventory-runs/${RUN}/entries` && method === "GET") {
      entryReads += 1;
      const items = saved.map((entry) => ({
        ...entry,
        article: { id: entry.articleId, name: kaffee.name, isActive: true, eans: [] },
        vendor: { id: DEKOWELT, name: "Dekowelt" },
        buyingPrice: 3.98,
        isValuationAdjusted: false,
        created: stamp,
        lastChanged: stamp,
        etag: `"e-${entry.id}"`,
      }));
      return Promise.resolve(
        json(200, {
          items,
          page: 1,
          pageSize: 25,
          pageCount: 1,
          matchCount: items.length,
        }),
      );
    }
    if (path === `/api/inventory-runs/${RUN}/lookup` && method === "GET") {
      if (parsed.searchParams.get("articleId") === ARTICLE_ID) {
        return Promise.resolve(json(200, kaffee, { ETag: kaffee.etag }));
      }
      if (options.ean === "found" && parsed.searchParams.get("ean") === EAN) {
        return Promise.resolve(json(200, kaffee, { ETag: kaffee.etag }));
      }
      return Promise.resolve(json(422, { status: 422, code: "noArticle", ean: EAN, traceId: "t" }));
    }
    if (path === `/api/inventory-runs/${RUN}/entries` && method === "POST" && options.commission) {
      // Commission goods are never counted (feature 017, FR-017): the save is refused with the article's name.
      return Promise.resolve(
        json(409, { status: 409, code: "commissionArticle", name: kaffee.name, traceId: "t" }),
      );
    }
    if (path === `/api/inventory-runs/${RUN}/entries` && method === "POST") {
      const body = JSON.parse(init!.body as string) as {
        id: string;
        articleId: string;
        quantity: number;
        valuation: number;
      };
      saved.unshift(body);
      return Promise.resolve(
        json(
          201,
          {
            id: body.id,
            article: { id: body.articleId, name: kaffee.name, isActive: true, eans: [] },
            vendor: { id: DEKOWELT, name: "Dekowelt" },
            buyingPrice: 3.98,
            valuation: body.valuation,
            isValuationAdjusted: false,
            quantity: body.quantity,
            created: stamp,
            lastChanged: stamp,
            etag: `"e-${body.id}"`,
            revaluedCount: revalued,
          },
          { ETag: `"e-${body.id}"` },
        ),
      );
    }
    if (path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (path === "/api/categories") return Promise.resolve(json(200, categories));
    if (path === "/api/stock-locations") return Promise.resolve(json(200, []));
    if (path === "/api/articles" && method === "GET") {
      return Promise.resolve(
        json(200, {
          items: [searchHit],
          page: 1,
          pageSize: 50,
          pageCount: 1,
          matchCount: 1,
          totalCount: 1,
        }),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage() {
  return render(
    <AuthContext.Provider value={auth}>
      <SessionContext.Provider value={{ user: counterUser, reload: async () => {} }}>
        <MemoryRouter initialEntries={[`/inventur/${RUN}`]}>
          <Routes>
            <Route path="/inventur/:id" element={<InventoryCapturePage />} />
          </Routes>
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const field = () =>
  screen.getByRole<HTMLInputElement>("textbox", { name: "EAN scannen oder eingeben" });
const countField = () => screen.getByRole<HTMLInputElement>("textbox", { name: "Anzahl" });
const statusText = () => screen.getByRole("status").textContent ?? "";

beforeEach(() => {
  setViewport(false);
  document.body.innerHTML = "";
  window.localStorage.clear();
  vi.clearAllMocks();
  saved = [];
  revalued = 0;
  entryReads = 0;
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("InventoryCapturePage: manual mode", () => {
  it("looks an EAN up, counts the article in the dialog, saves and shows the row on top", async () => {
    const user = userEvent.setup();
    serve({ ean: "found" });
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    await user.type(field(), `${EAN}{Enter}`);
    expect(await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeTruthy();
    expect(countField()).toBe(document.activeElement);

    await user.type(countField(), "3");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(statusText()).toContain("„Kaffeebohnen“: 3 erfasst."));
    expect(playSuccess).toHaveBeenCalledTimes(1);
    expect(saved).toHaveLength(1);
    expect(saved[0]).toMatchObject({ articleId: ARTICLE_ID, quantity: 3, valuation: 3.98 });
    expect(screen.queryByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeNull();
    expect(field()).toBe(document.activeElement);

    const rows = await screen.findAllByRole("row");
    expect(within(rows[1]!).getByText("Kaffeebohnen")).toBeTruthy();
    expect(within(rows[1]!).getByText("Neu")).toBeTruthy();
  });

  it("reads the entries again when the save revalued other entries", async () => {
    const user = userEvent.setup();
    revalued = 1;
    serve({ ean: "found" });
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
    await waitFor(() => expect(entryReads).toBe(1));

    await user.type(field(), `${EAN}{Enter}`);
    await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" });
    await user.type(countField(), "3");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(entryReads).toBe(2));
  });

  it("offers the no-match dialog for a miss, then the advanced search, and counts the picked article", async () => {
    const user = userEvent.setup();
    serve({ ean: "miss" });
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    await user.type(field(), `${EAN}{Enter}`);
    expect(await screen.findByText(`Kein Artikel mit der EAN ${EAN} gefunden.`)).toBeTruthy();
    expect(playError).toHaveBeenCalledTimes(1);

    await user.click(screen.getByRole("button", { name: "Erweiterte Suche" }));
    expect(await screen.findByRole("heading", { level: 2, name: "Artikel suchen" })).toBeTruthy();

    await user.click(screen.getByRole("button", { name: "Suchen" }));
    await user.click(await screen.findByRole("button", { name: "Auswählen" }));

    expect(await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeTruthy();
    expect(saved).toHaveLength(0);
  });

  it("a save refused as commission goods closes the count dialog and names the article (FR-017)", async () => {
    const user = userEvent.setup();
    serve({ ean: "found", commission: true });
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    await user.type(field(), `${EAN}{Enter}`);
    expect(await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeTruthy();
    await user.type(countField(), "3");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    expect(
      await screen.findByText("„Kaffeebohnen“ ist Kommissionsware und wird nicht gezählt."),
    ).toBeTruthy();
    expect(screen.queryByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeNull();
    expect(saved).toHaveLength(0);
  });

  it("the advanced search refuses commission goods the same way (FR-017)", async () => {
    const user = userEvent.setup();
    serve({ ean: "miss", commission: true });
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    await user.type(field(), `${EAN}{Enter}`);
    await user.click(await screen.findByRole("button", { name: "Erweiterte Suche" }));
    await user.click(screen.getByRole("button", { name: "Suchen" }));
    await user.click(await screen.findByRole("button", { name: "Auswählen" }));
    await user.type(await screen.findByRole("textbox", { name: "Anzahl" }), "2");
    await user.click(screen.getByRole("button", { name: "Speichern" }));

    expect(
      await screen.findByText("„Kaffeebohnen“ ist Kommissionsware und wird nicht gezählt."),
    ).toBeTruthy();
    expect(saved).toHaveLength(0);
  });

  it("has no accessibility violations with the count dialog open", async () => {
    const user = userEvent.setup();
    serve({ ean: "found" });
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    await user.type(field(), `${EAN}{Enter}`);
    expect(await screen.findByRole("heading", { level: 2, name: "Kaffeebohnen" })).toBeTruthy();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
