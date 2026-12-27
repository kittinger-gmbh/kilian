// Red until T036 (the capture page is still a placeholder). Contract for the implementation, as these tests define it
// (specs/007-inventur/contracts/ui-routes.md "Capture page", research R10 and R11):
//   - Route /inventur/:id renders InventoryCapturePage: the run is loaded with GET /api/inventory-runs/{id}, its
//     entries with GET /api/inventory-runs/{id}/entries?page=n (25 per page, newest first, matchCount = all entries).
//   - Field "EAN scannen oder eingeben" (hint "Enter übernimmt."), focused on load. Enter clears it at once and queues
//     the scan (useScanQueue, POST /api/inventory-runs/{id}/scans with {entryId, ean}).
//   - Checkbox "Automatikmodus" (hint "Jeder Scan zählt 1 Stück. Umschalten mit Alt+A."), stored per device.
//   - Results: StatusBar (role status for success, role alert for errors) and feedbackTones playSuccess / playError
//     (mocked here). Success: "„{Artikel}“ +1", "(deaktiviert)" for a deactivated article; the new row is first and
//     marked "Neu" for 2 s. Errors: noArticle → "Kein Artikel mit der EAN {ean} gefunden.", invalidEan →
//     "{input} ist keine gültige EAN.", notOpen → "Die Inventur ist geschlossen. Es kann nicht mehr gezählt werden."
//     (the page turns read-only).
//   - Pending scans: "{n} Scans werden gespeichert …" while requests are open.
//   - Table "Erfasste Artikel": columns Artikel, Lieferant, EK netto, Bewertung, Anzahl, Aktionen; count line
//     "{n} Einträge"; the Pagination nav "Seitennavigation" with "Weiter" / "Zurück".
//   - Closed run: note "Die Inventur ist geschlossen.", no field, no checkbox, no row actions.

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
import { formatEuro } from "../../../src/lib/formatEuro";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";

vi.mock("../../../src/components/camera/feedbackTones", () => ({
  playSuccess: vi.fn(),
  playError: vi.fn(),
}));

const RUN = "7d1f0c9e-3b2a-4c5d-8e9f-0a1b2c3d4e5f";
const EAN = "4006381333931";
const AUTO_KEY = "kilian.inventory.autoMode";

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

type RunStatus = "open" | "closed" | "booked";

const stamp = { at: "2026-11-07T09:00:00Z", by: "Ben Nutzer" };

function runFixture(status: RunStatus = "open") {
  return {
    id: RUN,
    location: { id: "s1", name: "Laden", isActive: true },
    inventoryDate: "2026-12-31",
    status,
    articleCount: 0,
    inventoryValue: 0,
    etag: '"r-open-v1"',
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

/** One entry as the entries list and the scan answer carry it. */
function entryFixture(id: string, name: string, active = true) {
  return {
    id,
    article: { id: `article-${id}`, name, isActive: active, eans: ["4006381333931"] },
    vendor: { id: "vendor-1", name: "Müller Großhandel" },
    buyingPrice: 3.98,
    valuation: 4.2,
    isValuationAdjusted: false,
    quantity: 1,
    created: stamp,
    lastChanged: stamp,
    etag: `"e-${id}"`,
  };
}

const savedFixture = (id: string, name: string, active = true) => ({
  ...entryFixture(id, name, active),
  revaluedCount: 0,
});

const fetchMock = vi.fn();
let run: ReturnType<typeof runFixture>;
let entries: ReturnType<typeof entryFixture>[];
/** Answers the next scan POST; tests replace it to refuse, delay or fail a scan. */
let scanReply: (body: { entryId: string; ean: string }) => Promise<Response>;

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

function entryPage(page: number) {
  const pageCount = Math.max(1, Math.ceil(entries.length / 25));
  return {
    items: entries.slice((page - 1) * 25, page * 25),
    page,
    pageSize: 25,
    pageCount,
    matchCount: entries.length,
  };
}

/** Fake server: the run, its entries and the scan endpoint. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const parsed = new URL(url, "http://localhost");
    if (parsed.pathname === `/api/inventory-runs/${RUN}` && method === "GET") {
      return Promise.resolve(json(200, run, { ETag: run.etag }));
    }
    if (parsed.pathname === `/api/inventory-runs/${RUN}/entries` && method === "GET") {
      return Promise.resolve(json(200, entryPage(Number(parsed.searchParams.get("page") ?? 1))));
    }
    if (parsed.pathname === `/api/inventory-runs/${RUN}/scans` && method === "POST") {
      return scanReply(JSON.parse(init!.body as string) as { entryId: string; ean: string });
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
const autoCheckbox = () => screen.getByRole("checkbox", { name: "Automatikmodus" });
const statusText = () => screen.getByRole("status").textContent ?? "";
const alertText = () => screen.getByRole("alert").textContent ?? "";

/** Opens the page and switches Automatikmodus on, as a counter does before scanning. */
async function openAutoMode(typist: ReturnType<typeof userEvent.setup>) {
  renderPage();
  await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });
  await typist.click(autoCheckbox());
  expect((autoCheckbox() as HTMLInputElement).checked).toBe(true);
}

/** Describes an element through its aria-describedby hint texts. */
function hintOf(element: HTMLElement): string {
  return (element.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

beforeEach(() => {
  setViewport(false);
  document.body.innerHTML = "";
  window.localStorage.clear();
  vi.clearAllMocks();
  run = runFixture("open");
  entries = [
    entryFixture("e3", "Filterkaffee"),
    entryFixture("e2", "Teebeutel"),
    entryFixture("e1", "Kakaopulver", false),
  ];
  scanReply = (body) => Promise.resolve(json(201, savedFixture(body.entryId, "Kaffeebohnen")));
  vi.stubGlobal("fetch", fetchMock);
  serve();
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("InventoryCapturePage: Automatikmodus (US2)", () => {
  it("focuses the EAN field on load, with its hint", async () => {
    renderPage();
    const input = await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    await waitFor(() => expect(document.activeElement).toBe(input));
    expect(hintOf(input)).toContain("Enter übernimmt.");
  });

  it("offers the Automatikmodus checkbox, off by default, with its hint", async () => {
    renderPage();
    await screen.findByRole("textbox", { name: "EAN scannen oder eingeben" });

    expect((autoCheckbox() as HTMLInputElement).checked).toBe(false);
    expect(hintOf(autoCheckbox())).toContain("Jeder Scan zählt 1 Stück. Umschalten mit Alt+A.");
  });

  it("stores the Automatikmodus choice on the device", async () => {
    const user = userEvent.setup();
    await openAutoMode(user);

    expect(window.localStorage.getItem(AUTO_KEY)).toBe("true");
  });

  it("clears the field at once and shows the scans still being saved", async () => {
    const user = userEvent.setup();
    scanReply = () => new Promise<Response>(() => {});
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);
    await user.type(field(), "4006381333948{Enter}");

    expect(field().value).toBe("");
    expect(await screen.findByText("2 Scans werden gespeichert …")).toBeTruthy();
  });

  it('shows "„{Artikel}“ +1" in the status bar, plays the success tone and puts the new row on top marked Neu', async () => {
    const user = userEvent.setup();
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);

    await waitFor(() => expect(statusText()).toContain("„Kaffeebohnen“ +1"));
    expect(statusText()).not.toContain("(deaktiviert)");
    expect(playSuccess).toHaveBeenCalledTimes(1);
    expect(playError).not.toHaveBeenCalled();

    const rows = await screen.findAllByRole("row");
    expect(within(rows[1]!).getByText("Kaffeebohnen")).toBeTruthy();
    expect(within(rows[1]!).getByText("Neu")).toBeTruthy();
  });

  it("drops the Neu marker after 2 seconds", async () => {
    const user = userEvent.setup();
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);
    expect(await screen.findByText("Neu")).toBeTruthy();

    await waitFor(() => expect(screen.queryByText("Neu")).toBeNull(), { timeout: 3000 });
  });

  it("names a deactivated article in the status bar as (deaktiviert)", async () => {
    const user = userEvent.setup();
    scanReply = (body) =>
      Promise.resolve(json(201, savedFixture(body.entryId, "Kaffeebohnen", false)));
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);

    await waitFor(() => expect(statusText()).toContain("„Kaffeebohnen“ +1 (deaktiviert)"));
  });

  it("shows the no-article message as an error and plays the error tone; the field stays usable", async () => {
    const user = userEvent.setup();
    scanReply = () =>
      Promise.resolve(json(422, { status: 422, code: "noArticle", ean: EAN, traceId: "t" }));
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);

    await waitFor(() => expect(alertText()).toContain(`Kein Artikel mit der EAN ${EAN} gefunden.`));
    expect(playError).toHaveBeenCalledTimes(1);
    expect(playSuccess).not.toHaveBeenCalled();
    expect(field().value).toBe("");
  });

  it("shows the invalid-EAN message as an error and plays the error tone", async () => {
    const user = userEvent.setup();
    scanReply = () =>
      Promise.resolve(json(422, { status: 422, code: "invalidEan", input: "abc", traceId: "t" }));
    await openAutoMode(user);

    await user.type(field(), "abc{Enter}");

    await waitFor(() => expect(alertText()).toContain("abc ist keine gültige EAN."));
    expect(playError).toHaveBeenCalledTimes(1);
  });

  it("shows the commission refusal with the article's name as an error and plays the error tone (FR-017)", async () => {
    const user = userEvent.setup();
    scanReply = () =>
      Promise.resolve(
        json(409, { status: 409, code: "commissionArticle", name: "Kaffeebohnen", traceId: "t" }),
      );
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);

    await waitFor(() =>
      expect(alertText()).toContain("„Kaffeebohnen“ ist Kommissionsware und wird nicht gezählt."),
    );
    expect(playError).toHaveBeenCalledTimes(1);
    expect(playSuccess).not.toHaveBeenCalled();
  });

  it("turns the page read-only when the run is no longer open (notOpen)", async () => {
    const user = userEvent.setup();
    scanReply = () => Promise.resolve(json(409, { status: 409, code: "notOpen", traceId: "t" }));
    await openAutoMode(user);

    await user.type(field(), `${EAN}{Enter}`);

    await waitFor(() =>
      expect(alertText()).toContain(
        "Die Inventur ist geschlossen. Es kann nicht mehr gezählt werden.",
      ),
    );
    expect(playError).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole("textbox", { name: "EAN scannen oder eingeben" })).toBeNull();
    expect(screen.queryByRole("checkbox", { name: "Automatikmodus" })).toBeNull();
  });
});

describe("InventoryCapturePage: entries table", () => {
  it("shows the columns, the count line and the entries newest first", async () => {
    renderPage();
    await screen.findByRole("table");

    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "Artikel",
      "EAN",
      "Lieferant",
      "EK netto",
      "Bewertung",
      "Anzahl",
      "Aktionen",
    ]);
    expect(screen.getByText("3 Einträge")).toBeTruthy();
    const rows = screen.getAllByRole("row");
    expect(within(rows[1]!).getByText("Filterkaffee")).toBeTruthy();
    expect(within(rows[1]!).getByText("Müller Großhandel")).toBeTruthy();
    expect(within(rows[1]!).getByText(formatEuro(3.98).replace(/\s/g, " "))).toBeTruthy();
    expect(within(rows[1]!).getByText(formatEuro(4.2).replace(/\s/g, " "))).toBeTruthy();
    expect(within(rows[1]!).getByText("4006381333931")).toBeTruthy();
  });

  it("shows no Gesamtwert column and the adjusted label as a pill left of the amount", async () => {
    entries = [
      { ...entryFixture("e1", "Filterkaffee"), quantity: 3, valuation: 1.1 },
      { ...entryFixture("e2", "Kakao"), quantity: 2.5, valuation: 2, isValuationAdjusted: true },
    ];
    renderPage();
    await screen.findByRole("table");

    const rows = screen.getAllByRole("row");
    const plain = within(rows[1]!);
    expect(plain.getByText("1,10 €")).toBeTruthy();
    expect(screen.queryByRole("columnheader", { name: "Gesamtwert" })).toBeNull();
    expect(plain.queryByText("angepasst")).toBeNull();
    const adjusted = within(rows[2]!);
    const pill = adjusted.getByText("angepasst");
    const amount = within(pill.parentElement!).getByText("2,00 €");
    expect(pill.compareDocumentPosition(amount) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("pages the entries of more than 25 with the pagination", async () => {
    entries = Array.from({ length: 30 }, (_, index) =>
      entryFixture(`e${index}`, `Artikel ${String(index).padStart(2, "0")}`),
    );
    renderPage();
    await screen.findByRole("table");

    expect(screen.getByText("30 Einträge")).toBeTruthy();
    const pagination = screen.getByRole("navigation", { name: "Seitennavigation" });
    expect(within(pagination).getByRole("button", { name: "Weiter" })).toBeTruthy();

    await userEvent.setup().click(within(pagination).getByRole("button", { name: "Weiter" }));

    await waitFor(() =>
      expect(fetchMock.mock.calls.some(([url]) => String(url).includes("entries?page=2"))).toBe(
        true,
      ),
    );
    expect(screen.getByText("30 Einträge")).toBeTruthy();
  });
});

describe("InventoryCapturePage: closed run", () => {
  it("shows the closed note and no scanning controls or row actions", async () => {
    run = runFixture("closed");
    renderPage();
    await screen.findByRole("table");

    expect(screen.getByText("Die Inventur ist geschlossen.")).toBeTruthy();
    expect(screen.queryByRole("textbox", { name: "EAN scannen oder eingeben" })).toBeNull();
    expect(screen.queryByRole("checkbox", { name: "Automatikmodus" })).toBeNull();
    expect(screen.queryByRole("button", { name: /bearbeiten$/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /löschen$/ })).toBeNull();
  });
});

describe("InventoryCapturePage: accessibility", () => {
  it("has no axe violations with auto mode on and entries listed", async () => {
    const user = userEvent.setup();
    const { container } = renderPage();
    await screen.findByRole("table");
    await user.click(autoCheckbox());

    expect((await axe(container)).violations).toEqual([]);
  });
});

describe("InventoryCapturePage: EAN column", () => {
  it("shows the first EAN, +n with all EANs in the title, and a dash without EANs", async () => {
    const withEans = (id: string, name: string, eans: string[]) => {
      const entry = entryFixture(id, name);
      return { ...entry, article: { ...entry.article, eans } };
    };
    entries = [
      withEans("e3", "Drei", ["4006381333931", "4012345678901", "9780306406157"]),
      withEans("e2", "Eine", ["4006381333931"]),
      withEans("e1", "Keine", []),
    ];
    renderPage();
    await screen.findByRole("table");

    const rows = screen.getAllByRole("row");
    const three = within(rows[1]!);
    expect(three.getByText("4006381333931")).toBeTruthy();
    expect(three.getByText("+2")).toBeTruthy();
    const cell = three.getByText("4006381333931").closest("td")!;
    expect(cell.getAttribute("title")).toBe("4006381333931, 4012345678901, 9780306406157");
    const one = within(rows[2]!);
    expect(one.getByText("4006381333931")).toBeTruthy();
    expect(one.queryByText(/^\+/)).toBeNull();
    expect(one.getByText("4006381333931").closest("td")!.getAttribute("title")).toBeNull();
    const none = within(rows[3]!);
    expect(none.getByText("–")).toBeTruthy();
  });
});
