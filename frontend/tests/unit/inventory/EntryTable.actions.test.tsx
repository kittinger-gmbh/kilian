// Edit and delete of an entry on the capture page (ui-routes "Capture page" table and "Count dialog"; T046, T049).
// The row actions live in the "Aktionen" column of the entries table; the page wires them to the count dialog (edit mode,
// the article is read with `GET …/lookup?articleId=`), the confirmation dialog (delete) and the writes with `If-Match`.
// Red until T049: the table has no actions yet.

import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { MemoryRouter, Route, Routes } from "react-router";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { InventoryCapturePage } from "../../../src/sections/inventory/InventoryCapturePage";
import { playError, playSuccess } from "../../../src/sections/inventory/feedbackTones";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";

vi.mock("../../../src/sections/inventory/feedbackTones", () => ({
  playSuccess: vi.fn(),
  playError: vi.fn(),
}));

const RUN = "7d1f0c9e-3b2a-4c5d-8e9f-0a1b2c3d4e5f";
const ARTICLE_ID = "0195f6a0-0000-7000-8000-000000000001";
const ENTRY_ID = "0195f6a0-0000-7000-8000-00000000e001";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const ARTICLE_NAME = "Kaffeebohnen";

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

function runWith(status: "open" | "closed") {
  return {
    id: RUN,
    location: { id: "s1", name: "Laden", isActive: true },
    inventoryDate: "2026-12-31",
    status,
    articleCount: 1,
    inventoryValue: 7.96,
    etag: `"r-${status}-v1"`,
    stichzeitpunkt: "2026-12-31T23:59:59.9999999+01:00",
    cutoffPassed: false,
    closableFrom: "2027-01-01",
    hasEntries: true,
    movement: null,
    created: stamp,
    lastChanged: stamp,
    booked: null,
  };
}

const article = {
  id: ARTICLE_ID,
  name: ARTICLE_NAME,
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

interface StoredEntry {
  id: string;
  quantity: number;
  valuation: number;
  isValuationAdjusted: boolean;
  etag: string;
}

const fetchMock = vi.fn();
let entry: StoredEntry;
let entryGets: number;

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

function entryView(current: StoredEntry) {
  return {
    id: current.id,
    article: { id: ARTICLE_ID, name: ARTICLE_NAME, isActive: true, eans: [] },
    vendor: { id: DEKOWELT, name: "Dekowelt" },
    buyingPrice: 3.98,
    valuation: current.valuation,
    isValuationAdjusted: current.isValuationAdjusted,
    quantity: current.quantity,
    created: stamp,
    lastChanged: stamp,
    etag: current.etag,
  };
}

interface ServeOptions {
  status?: "open" | "closed";
  /** How the next write answers: "ok", a changed entry (412), or the run closed meanwhile (409 notOpen). */
  put?: "ok" | "conflict" | "notOpen";
  remove?: "ok" | "conflict";
}

/** Fake server: the run, the entries (one stored entry), the article lookup, and the update and delete of the entry. */
function serve(options: ServeOptions = {}) {
  const status = options.status ?? "open";
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const parsed = new URL(url, "http://localhost");
    const path = parsed.pathname;
    const ifMatch = new Headers(init?.headers).get("If-Match");
    if (path === `/api/inventory-runs/${RUN}` && method === "GET") {
      const run = runWith(status);
      return Promise.resolve(json(200, run, { ETag: run.etag }));
    }
    if (path === `/api/inventory-runs/${RUN}/entries` && method === "GET") {
      entryGets += 1;
      const items = entry.quantity > 0 ? [entryView(entry)] : [];
      return Promise.resolve(
        json(200, { items, page: 1, pageSize: 25, pageCount: 1, matchCount: items.length }),
      );
    }
    if (path === `/api/inventory-runs/${RUN}/lookup` && method === "GET") {
      if (parsed.searchParams.get("articleId") === ARTICLE_ID) {
        return Promise.resolve(json(200, article, { ETag: article.etag }));
      }
      return Promise.resolve(json(422, { status: 422, code: "noArticle", traceId: "t" }));
    }
    if (path === `/api/inventory-runs/${RUN}/entries/${ENTRY_ID}` && method === "PUT") {
      if (options.put === "notOpen") {
        return Promise.resolve(json(409, { status: 409, code: "notOpen", traceId: "t" }));
      }
      if (options.put === "conflict" || ifMatch !== entry.etag) {
        return Promise.resolve(json(412, entryView(entry), { ETag: entry.etag }));
      }
      const body = JSON.parse(init!.body as string) as { quantity: number; valuation: number };
      entry = {
        ...entry,
        quantity: body.quantity,
        valuation: body.valuation,
        etag: `"e-${entry.quantity}-${body.quantity}"`,
      };
      return Promise.resolve(
        json(200, { ...entryView(entry), revaluedCount: 0 }, { ETag: entry.etag }),
      );
    }
    if (path === `/api/inventory-runs/${RUN}/entries/${ENTRY_ID}` && method === "DELETE") {
      if (options.remove === "conflict" || ifMatch !== entry.etag) {
        return Promise.resolve(json(412, entryView(entry), { ETag: entry.etag }));
      }
      entry = { ...entry, quantity: 0 };
      return Promise.resolve(new Response(null, { status: 204 }));
    }
    if (path === "/api/vendors") return Promise.resolve(json(200, []));
    if (path === "/api/categories") return Promise.resolve(json(200, []));
    if (path === "/api/stock-locations") return Promise.resolve(json(200, []));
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
const valuationField = () => screen.getByRole<HTMLInputElement>("textbox", { name: "Bewertung" });
const statusText = () => screen.getByRole("status").textContent ?? "";
const editButton = () => screen.getByRole("button", { name: `Eintrag ${ARTICLE_NAME} bearbeiten` });
const deleteButton = () => screen.getByRole("button", { name: `Eintrag ${ARTICLE_NAME} löschen` });

/** The table row of the stored entry, once it is listed. */
async function entryRow(): Promise<HTMLElement> {
  const rows = await screen.findAllByRole("row");
  const row = rows.find((candidate) => within(candidate).queryByText(ARTICLE_NAME));
  if (!row) throw new Error("the entry row is not listed");
  return row;
}

function writesOf(method: "PUT" | "DELETE") {
  return fetchMock.mock.calls.filter(
    ([, init]) => (init as RequestInit | undefined)?.method === method,
  );
}

beforeEach(() => {
  setViewport(false);
  document.body.innerHTML = "";
  window.localStorage.clear();
  vi.clearAllMocks();
  entry = {
    id: ENTRY_ID,
    quantity: 2,
    valuation: 3.98,
    isValuationAdjusted: false,
    etag: '"e-1"',
  };
  entryGets = 0;
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("InventoryCapturePage: edit and delete of an entry", () => {
  it("opens the count dialog with the entry's values, saves with If-Match and updates the row", async () => {
    const user = userEvent.setup();
    serve();
    renderPage();
    await entryRow();

    await user.click(editButton());
    expect(await screen.findByRole("heading", { level: 2, name: ARTICLE_NAME })).toBeTruthy();
    expect(countField().value).toBe("2");
    expect(countField()).toBe(document.activeElement);
    expect(countField().selectionStart).toBe(0);
    expect(countField().selectionEnd).toBe(countField().value.length);
    expect(valuationField().value).toBe("3,98");

    // The prefilled and selected count is replaced by typing.
    await user.keyboard("5{Enter}");

    await waitFor(() => expect(statusText()).toContain("„Kaffeebohnen“: 5 erfasst."));
    expect(playSuccess).toHaveBeenCalledTimes(1);
    expect(writesOf("PUT")).toHaveLength(1);
    const [url, init] = writesOf("PUT")[0]!;
    expect(String(url)).toContain(`/api/inventory-runs/${RUN}/entries/${ENTRY_ID}`);
    expect(new Headers((init as RequestInit).headers).get("If-Match")).toBe('"e-1"');
    expect(JSON.parse((init as RequestInit).body as string)).toMatchObject({
      quantity: 5,
      valuation: 3.98,
    });
    expect(screen.queryByRole("heading", { level: 2, name: ARTICLE_NAME })).toBeNull();
    expect(within(await entryRow()).getByText("5")).toBeTruthy();
    expect(field()).toBe(document.activeElement);
  });

  it("asks before deleting, deletes with If-Match and returns the focus to the EAN field", async () => {
    const user = userEvent.setup();
    serve();
    renderPage();
    await entryRow();

    await user.click(deleteButton());
    const dialog = await screen.findByRole("alertdialog", {
      name: `Eintrag „${ARTICLE_NAME}“ (2) löschen?`,
    });
    expect(dialog).toBeTruthy();
    expect(screen.getByRole("button", { name: "Abbrechen" })).toBe(document.activeElement);

    await user.click(screen.getByRole("button", { name: "Abbrechen" }));
    expect(writesOf("DELETE")).toHaveLength(0);
    expect(field()).toBe(document.activeElement);

    await user.click(deleteButton());
    await user.click(await screen.findByRole("button", { name: "Endgültig löschen" }));

    await waitFor(() => expect(screen.queryByText(ARTICLE_NAME, { selector: "a" })).toBeNull());
    expect(writesOf("DELETE")).toHaveLength(1);
    expect(new Headers((writesOf("DELETE")[0]![1] as RequestInit).headers).get("If-Match")).toBe(
      '"e-1"',
    );
    expect(statusText()).toContain(ARTICLE_NAME);
    expect(field()).toBe(document.activeElement);
  });

  it("reports a changed entry on save (412), reads the entries again and closes the dialog", async () => {
    const user = userEvent.setup();
    serve({ put: "conflict" });
    renderPage();
    await entryRow();
    const before = entryGets;

    await user.click(editButton());
    await user.keyboard("5{Enter}");

    expect(
      await screen.findByText(
        "Diese Inventur wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
      ),
    ).toBeTruthy();
    await waitFor(() => expect(entryGets).toBeGreaterThan(before));
    expect(screen.queryByRole("heading", { level: 2, name: ARTICLE_NAME })).toBeNull();
    expect(field()).toBe(document.activeElement);
  });

  it("reports a changed entry on delete (412), reads the entries again and keeps the focus in the EAN field", async () => {
    const user = userEvent.setup();
    serve({ remove: "conflict" });
    renderPage();
    await entryRow();
    const before = entryGets;

    await user.click(deleteButton());
    await user.click(await screen.findByRole("button", { name: "Endgültig löschen" }));

    expect(
      await screen.findByText(
        "Diese Inventur wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
      ),
    ).toBeTruthy();
    await waitFor(() => expect(entryGets).toBeGreaterThan(before));
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(field()).toBe(document.activeElement);
  });

  it("turns the page read-only when the run was closed meanwhile (409 notOpen)", async () => {
    const user = userEvent.setup();
    serve({ put: "notOpen" });
    renderPage();
    await entryRow();

    await user.click(editButton());
    await user.keyboard("5{Enter}");

    expect(
      await screen.findByText("Die Inventur ist geschlossen. Es kann nicht mehr gezählt werden."),
    ).toBeTruthy();
    expect(playError).toHaveBeenCalled();
    expect(screen.queryByRole("button", { name: `Eintrag ${ARTICLE_NAME} bearbeiten` })).toBeNull();
    expect(screen.queryByRole("textbox", { name: "EAN scannen oder eingeben" })).toBeNull();
  });

  it("offers no edit and delete actions on a closed run", async () => {
    serve({ status: "closed" });
    renderPage();
    await entryRow();

    expect(screen.queryByRole("button", { name: `Eintrag ${ARTICLE_NAME} bearbeiten` })).toBeNull();
    expect(screen.queryByRole("button", { name: `Eintrag ${ARTICLE_NAME} löschen` })).toBeNull();
    expect(screen.getByText("Die Inventur ist geschlossen.")).toBeTruthy();
  });

  it("has no axe violations with the row actions", async () => {
    serve();
    const { container } = renderPage();
    await entryRow();

    expect((await axe(container)).violations).toEqual([]);
  });
});
