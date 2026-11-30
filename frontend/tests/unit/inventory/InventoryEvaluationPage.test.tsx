import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { json, renderAt, text } from "../detailsTestUtils";
import { chooseOption } from "../selectHelpers";
import { setViewport } from "../shellTestUtils";

// Contract (specs/007-inventur/contracts/ui-routes.md, "Evaluation page"; tasks T053):
//   - `/inventur/{id}/auswertung` (permission `inventory.view`), browser title "Auswertung {Inventur} – KILIAN".
//   - Summary block (labelled group "Zusammenfassung", assumed name): "Artikel", "Gezählter Wert", "Bestandswert",
//     "Wert der Differenzen", each "angezeigt / gesamt".
//   - Radio group "Anzeige" with "Alle anzeigen", "Nur Differenzen anzeigen", "Nur Fehlende anzeigen" (SegmentedControl).
//   - Filter row (desktop: "Filter {Name}" controls; phone: disclosure "Filter" with stacked labels): Artikel, Lieferant,
//     Wert, Bestand, Gezählt, Differenz (each range one field with a von/bis popover, feature 008); "Filter zurücksetzen" keeps the view.
//   - Count line "{n} von {total} Artikeln"; table with 50 rows per page and pagination.
//   - Columns Artikel, Lieferant, Wert ("Bewertung" / "EK netto" muted), Bestand, Gezählt, Differenz
//     (signed: "+2", "−2", "0"); booked runs: "Bestand alt", "Bestand neu", "Korrektur".
//   - Stock line: "Stichtag 31.12.2026 · Bestand zum 31.12.2026, 23:59:59", or while the Stichzeitpunkt has not been
//     reached "Stichtag 31.12.2026 · Aktueller Bestand – wird am 31.12.2026 um 23:59:59 festgeschrieben".
//   - Everything the page shows lives in the address (view, filters, page); no admin actions for a User.

const RUN = "0195f6a0-0000-7000-8000-000000000010";
const LAGER = "00000000-0000-0000-0000-0000000000e1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const ALTLIEFERANT = "00000000-0000-0000-0000-0000000000a2";
const PATH = `/inventur/${RUN}/auswertung`;

const stamp = { at: "2026-03-01T10:00:00Z", by: "Erika Muster" };

const inventoryUser: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.inventory.view",
    "inventory.view",
    "inventory.count",
  ] as CurrentUser["permissions"],
};

const inventoryAdmin: CurrentUser = {
  ...inventoryUser,
  role: "Admin",
  permissions: [
    "sections.inventory.view",
    "inventory.view",
    "inventory.count",
    "inventory.manage",
  ] as CurrentUser["permissions"],
};

/** An open run; the stock refers to the Stichzeitpunkt that has passed (stockIsCurrent false). */
function runOf(overrides: Record<string, unknown> = {}) {
  return {
    id: RUN,
    location: { id: LAGER, name: "Laden", isActive: true },
    inventoryDate: "2026-12-31",
    status: "open",
    articleCount: 4,
    inventoryValue: 60.9,
    etag: '"r1"',
    stichzeitpunkt: "2026-12-31T23:59:59.9999999",
    cutoffPassed: true,
    closableFrom: "2027-01-01",
    hasEntries: true,
    movement: null,
    created: stamp,
    lastChanged: stamp,
    booked: null,
    ...overrides,
  };
}

/** One evaluation row; `difference` and `countedValue` follow from the counts and the unit value. */
function evaluationRow(
  n: number,
  name: string,
  vendor: string,
  calculationFactor: number,
  unitValue: number,
  valueBasis: "valuation" | "buyingPrice",
  stock: number,
  counted: number,
  manufacturerNumber: string | null = null,
  eans: string[] = ["4006381333931"],
) {
  return {
    article: {
      id: `0195f6a0-0000-7000-8000-0000000001${String(n).padStart(2, "0")}`,
      name,
      manufacturerNumber,
      isActive: true,
      eans,
    },
    vendor: { id: vendor === "Dekowelt" ? DEKOWELT : ALTLIEFERANT, name: vendor },
    calculationFactor,
    unitValue,
    valueBasis,
    stock,
    counted,
    difference: counted - stock,
    countedValue: counted * unitValue,
    valuations:
      counted === 0
        ? []
        : [{ unitValue, isAdjusted: false, counted, countedValue: counted * unitValue }],
  };
}

const ROW_A = evaluationRow(
  1,
  "Kerzen Stumpen rot",
  "Dekowelt",
  2.5,
  4.2,
  "valuation",
  10,
  12,
  "KS-01",
);
const ROW_B = evaluationRow(2, "Teelicht weiß", "Altlieferant", 2, 1.5, "buyingPrice", 5, 3);
const ROW_C = evaluationRow(3, "Duftöl Lavendel", "Dekowelt", 2.5, 3, "valuation", 4, 0);
const ROW_D = evaluationRow(4, "Kerzenständer Eiche", "Dekowelt", 2.5, 2, "valuation", 3, 3);

const ALL_ROWS = [ROW_A, ROW_B, ROW_C, ROW_D];
const DIFFERENCE_ROWS = [ROW_A, ROW_B, ROW_C];

const SUMMARY_ALL = {
  articleCount: 4,
  countedValue: 60.9,
  stockValue: 67.5,
  differenceValue: -6.6,
};
const SUMMARY_DIFFERENCES = {
  articleCount: 3,
  countedValue: 54.9,
  stockValue: 61.5,
  differenceValue: -6.6,
};

const VENDORS = [
  { id: DEKOWELT, name: "Dekowelt" },
  { id: ALTLIEFERANT, name: "Altlieferant" },
];

interface EvaluationFixture {
  rows?: unknown[];
  matchCount?: number;
  totalCount?: number;
  page?: number;
  pageCount?: number;
  stockIsCurrent?: boolean;
  frozen?: boolean;
}

/** The evaluation answer for the view in the query; the default is the full example (view all). */
function evaluationBody(view: string | null, fixture: EvaluationFixture = {}) {
  const differences = view === "differences";
  const rows = fixture.rows ?? (differences ? DIFFERENCE_ROWS : ALL_ROWS);
  return {
    rows,
    page: fixture.page ?? 1,
    pageSize: 50,
    pageCount: fixture.pageCount ?? 1,
    matchCount: fixture.matchCount ?? (differences ? 3 : 4),
    totalCount: fixture.totalCount ?? 4,
    stockAt: "2026-12-31T23:59:59.9999999",
    stockIsCurrent: fixture.stockIsCurrent ?? false,
    frozen: fixture.frozen ?? false,
    summary: {
      shown: differences ? SUMMARY_DIFFERENCES : SUMMARY_ALL,
      all: SUMMARY_ALL,
    },
    options: { vendors: VENDORS, calculationFactors: [2, 2.5] },
  };
}

let fetchMock: ReturnType<typeof vi.fn>;

/** Answers the run and its evaluation; `fixture` shapes the evaluation, `run` the header. */
function serve(fixture: EvaluationFixture = {}, run: Record<string, unknown> = runOf()) {
  fetchMock.mockImplementation((url: string) => {
    const parsed = new URL(url, "http://localhost");
    if (parsed.pathname === `/api/inventory-runs/${RUN}`) {
      return Promise.resolve(json(200, run, { ETag: '"r1"' }));
    }
    if (parsed.pathname === `/api/inventory-runs/${RUN}/evaluation`) {
      return Promise.resolve(json(200, evaluationBody(parsed.searchParams.get("view"), fixture)));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** The query strings of the evaluation requests, in order. */
const evaluationQueries = () =>
  fetchMock.mock.calls
    .map(([url]) => new URL(String(url), "http://localhost"))
    .filter((url) => url.pathname.endsWith("/evaluation"))
    .map((url) => url.searchParams);

const summaryGroup = () => screen.getByRole("group", { name: "Zusammenfassung" });
const table = () => screen.getByRole("table");
const rowOf = (name: string) => screen.getByText(name).closest("tr") as HTMLElement;
const viewGroup = () => screen.getByRole("radiogroup", { name: "Anzeige" });
const searchOf = (router: ReturnType<typeof renderAt>) => router.state.location.search;

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});

describe("Auswertung page: header and summary", () => {
  it("names the page after the run in the title and the stock line", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    await waitFor(() =>
      expect(document.title).toBe("Auswertung Inventur Laden zum 31.12.2026 – KILIAN"),
    );
    expect(text(document.body)).toContain("Stichtag 31.12.2026 · Bestand zum 31.12.2026, 23:59:59");
  });

  it("shows the current stock line while the Stichzeitpunkt has not been reached", async () => {
    serve({ stockIsCurrent: true }, runOf({ cutoffPassed: false }));
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(text(document.body)).toContain(
      "Aktueller Bestand – wird am 31.12.2026 um 23:59:59 festgeschrieben",
    );
    expect(text(document.body)).not.toContain("Bestand zum 31.12.2026, 23:59:59");
  });

  it("shows the four summary figures as shown / total", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    const summary = text(summaryGroup());
    for (const label of ["Artikel", "Gezählter Wert", "Bestandswert", "Wert der Differenzen"]) {
      expect(summary).toContain(label);
    }
    expect(summary).toContain("60,90 €");
    expect(summary).toContain("67,50 €");
    expect(summary).toMatch(/[−-]6,60 €/);
  });

  it("shows the shown and the total values when a view narrows the rows", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    await userEvent.click(
      within(viewGroup()).getByRole("radio", { name: "Nur Differenzen anzeigen" }),
    );
    await waitFor(() => expect(searchOf(router)).toContain("view=differences"));
    await screen.findByText("3 von 4 Artikeln");
    const summary = text(summaryGroup());
    expect(summary).toContain("54,90 €");
    expect(summary).toContain("60,90 €");
  });
});

describe("Auswertung page: view and filters", () => {
  it("offers the three views as a radio group, all shown by default", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    const radios = within(viewGroup()).getAllByRole("radio");
    expect(radios.map((radio) => radio.textContent)).toEqual([
      "Alle anzeigen",
      "Nur Differenzen anzeigen",
      "Nur Fehlende anzeigen",
    ]);
    expect(
      within(viewGroup())
        .getByRole("radio", { name: "Alle anzeigen" })
        .getAttribute("aria-checked"),
    ).toBe("true");
    expect(screen.getByText("4 von 4 Artikeln")).toBeTruthy();
  });

  it("writes the chosen view to the address and asks the server for it", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    await userEvent.click(
      within(viewGroup()).getByRole("radio", { name: "Nur Fehlende anzeigen" }),
    );
    await waitFor(() => expect(searchOf(router)).toContain("view=missing"));
    await waitFor(() =>
      expect(evaluationQueries().some((params) => params.get("view") === "missing")).toBe(true),
    );
  });

  it("moves between the views with the arrow keys", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    const first = within(viewGroup()).getByRole("radio", { name: "Alle anzeigen" });
    first.focus();
    await userEvent.keyboard("{ArrowRight}");
    await waitFor(() => expect(searchOf(router)).toContain("view=differences"));
    expect(
      within(viewGroup())
        .getByRole("radio", { name: "Nur Differenzen anzeigen" })
        .getAttribute("aria-checked"),
    ).toBe("true");
  });

  it("shows the filter row with the article, vendor and value filters and one field per range", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(screen.getByRole("textbox", { name: /^Filter Artikel/ })).toBeTruthy();
    for (const name of [/^Filter Lieferant/, /^Filter Wert/]) {
      expect(screen.getByRole("combobox", { name })).toBeTruthy();
    }
    expect(screen.queryByRole("combobox", { name: /^Filter Kalkulation/ })).toBeNull();
    // A range is one field; its von and bis inputs appear in a popover.
    for (const name of [/^Filter Bestand/, /^Filter Gezählt/, /^Filter Differenz/]) {
      expect(screen.getByRole("button", { name })).toBeTruthy();
    }
    expect(screen.queryByRole("textbox", { name: /^Filter Bestand von/ })).toBeNull();
    expect(screen.getByRole("button", { name: "Filter zurücksetzen" })).toBeTruthy();
  });

  it("opens the range popover, shows the range in the field and sends it to the server", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    expect(screen.getByRole("button", { name: /^Filter Differenz/ }).textContent).toBe("Differenz");
    await userEvent.click(screen.getByRole("button", { name: /^Filter Differenz/ }));
    await userEvent.type(screen.getByRole("textbox", { name: "Filter Differenz von" }), "-3");
    await userEvent.type(screen.getByRole("textbox", { name: "Filter Differenz bis" }), "2,5");

    expect(screen.getByRole("button", { name: /^Filter Differenz/ }).textContent).toBe("-3 – 2,5");
    await waitFor(() => expect(evaluationQueries().at(-1)!.get("differenceFrom")).toBe("-3"));
    expect(evaluationQueries().at(-1)!.get("differenceTo")).toBe("2.5");
    expect(searchOf(router)).toContain("differenceFrom=-3");
  });

  it("puts a reversed range in order: the filter works and the field shows von below bis", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: /^Filter Bestand/ }));
    await userEvent.type(screen.getByRole("textbox", { name: "Filter Bestand von" }), "20");
    await userEvent.type(screen.getByRole("textbox", { name: "Filter Bestand bis" }), "5");
    await waitFor(() => expect(evaluationQueries().at(-1)!.get("stockFrom")).toBe("5"));
    expect(evaluationQueries().at(-1)!.get("stockTo")).toBe("20");

    await userEvent.keyboard("{Escape}");
    expect(screen.getByRole("button", { name: /^Filter Bestand/ }).textContent).toBe("5 – 20");
  });

  it("writes the article filter to the address and sends it to the server", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    await userEvent.type(screen.getByRole("textbox", { name: /^Filter Artikel/ }), "Kerze");
    await waitFor(() => expect(searchOf(router)).toContain("article=Kerze"));
    await waitFor(() =>
      expect(evaluationQueries().some((params) => params.get("article") === "Kerze")).toBe(true),
    );
  });

  it("writes the vendor filter to the address", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    await chooseOption(screen.getByRole("combobox", { name: /^Filter Lieferant/ }), "Dekowelt");
    await waitFor(() => expect(searchOf(router)).toContain(`vendorId=${DEKOWELT}`));
  });

  it("restores the view and the filters from the address", async () => {
    serve();
    renderAt(`${PATH}?view=missing&article=Kerze&stockFrom=1`, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(
      within(viewGroup())
        .getByRole("radio", { name: "Nur Fehlende anzeigen" })
        .getAttribute("aria-checked"),
    ).toBe("true");
    expect(screen.getByRole<HTMLInputElement>("textbox", { name: /^Filter Artikel/ }).value).toBe(
      "Kerze",
    );
    expect(
      evaluationQueries().some(
        (params) =>
          params.get("view") === "missing" &&
          params.get("article") === "Kerze" &&
          params.get("stockFrom") === "1",
      ),
    ).toBe(true);
  });

  it("resets the filters but keeps the view", async () => {
    serve();
    const router = renderAt(`${PATH}?view=differences&article=Kerze&stockFrom=1`, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    await userEvent.click(screen.getByRole("button", { name: "Filter zurücksetzen" }));
    await waitFor(() => expect(searchOf(router)).not.toContain("article="));
    expect(searchOf(router)).not.toContain("stockFrom=");
    expect(searchOf(router)).toContain("view=differences");
  });

  it("shows the filters behind the disclosure Filter on phones", async () => {
    setViewport(true);
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(screen.queryByRole("textbox", { name: "Artikel" })).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Filter" }));
    expect(screen.getByRole("textbox", { name: "Artikel" })).toBeTruthy();
  });

  it("has no disclosure Filter on desktop", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(screen.queryByRole("button", { name: "Filter" })).toBeNull();
  });
});

describe("Auswertung page: table", () => {
  it("shows the columns of the evaluation", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    const headers = within(table())
      .getAllByRole("columnheader")
      .map((cell) => text(cell));
    expect(headers).toEqual(
      expect.arrayContaining([
        "Artikel",
        "EAN",
        "Lieferant",
        "Wert",
        "Bestand",
        "Gezählt",
        "Differenz",
      ]),
    );
    expect(headers).not.toContain("Kalkulation");
    expect(headers).not.toContain("Gesamtwert");
    expect(headers.at(-1)).toBe("Differenz");
    expect(headers).not.toContain("Bestand alt");
  });

  it("shows the value with its basis: the valuation or EK netto", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(within(rowOf("Kerzen Stumpen rot")).getByText("4,20 €")).toBeTruthy();
    expect(within(rowOf("Kerzen Stumpen rot")).getByText("Bewertung")).toBeTruthy();
    expect(within(rowOf("Teelicht weiß")).getByText("1,50 €")).toBeTruthy();
    expect(within(rowOf("Teelicht weiß")).getByText("EK netto")).toBeTruthy();
    // The basis is a pill on the left, the amount follows it in the same cell.
    const pill = within(rowOf("Kerzen Stumpen rot")).getByText("Bewertung");
    const amount = within(rowOf("Kerzen Stumpen rot")).getByText("4,20 €");
    expect(pill.parentElement).toBe(amount.parentElement);
    expect(pill.compareDocumentPosition(amount) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("shows the signed differences", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(within(rowOf("Kerzen Stumpen rot")).getByText("+2")).toBeTruthy();
    expect(within(rowOf("Teelicht weiß")).getByText("−2")).toBeTruthy();
    expect(within(rowOf("Duftöl Lavendel")).getByText("−4")).toBeTruthy();
    expect(within(rowOf("Kerzenständer Eiche")).getByText("0")).toBeTruthy();
  });

  it("shows the manufacturer number under the article name", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(within(rowOf("Kerzen Stumpen rot")).getByText("KS-01")).toBeTruthy();
  });

  it("pages the rows and writes the page to the address", async () => {
    serve({ pageCount: 3, totalCount: 120, matchCount: 120 });
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    const nav = screen.getByRole("navigation", { name: "Seitennavigation" });
    await userEvent.click(within(nav).getByRole("button", { name: "Weiter" }));
    await waitFor(() => expect(searchOf(router)).toContain("page=2"));
    await waitFor(() =>
      expect(evaluationQueries().some((params) => params.get("page") === "2")).toBe(true),
    );
  });

  it("offers no admin actions to a User", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(screen.queryByRole("button", { name: /schließen/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Differenzen ausbuchen/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Wieder öffnen/ })).toBeNull();
  });

  it("shows the booking columns for a booked run", async () => {
    serve(
      { frozen: true },
      runOf({ status: "booked", booked: stamp, movement: null, cutoffPassed: true }),
    );
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");
    const headers = within(table())
      .getAllByRole("columnheader")
      .map((cell) => text(cell));
    expect(headers).toEqual(expect.arrayContaining(["Bestand alt", "Bestand neu", "Korrektur"]));
  });

  it("has no accessibility violations", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

const group = (unitValue: number, isAdjusted: boolean, counted: number) => ({
  unitValue,
  isAdjusted,
  counted,
  countedValue: counted * unitValue,
});

describe("Auswertung page: EAN column", () => {
  it("shows the first EAN, +n with a title listing all, and a dash without EANs", async () => {
    const rows = [
      evaluationRow(1, "Drei EANs", "Dekowelt", 2, 1, "valuation", 1, 1, null, [
        "4006381333931",
        "4012345678901",
        "9780306406157",
      ]),
      evaluationRow(2, "Eine EAN", "Dekowelt", 2, 1, "valuation", 1, 1, null, ["4006381333931"]),
      evaluationRow(3, "Keine EAN", "Dekowelt", 2, 1, "valuation", 1, 1, null, []),
    ];
    serve({ rows, matchCount: 3, totalCount: 3 });
    renderAt(PATH, inventoryUser);
    await screen.findByText("Drei EANs");

    const three = within(rowOf("Drei EANs"));
    expect(three.getByText("4006381333931")).toBeTruthy();
    expect(three.getByText("+2")).toBeTruthy();
    expect(three.getByText("4006381333931").closest("td")!.getAttribute("title")).toBe(
      "4006381333931, 4012345678901, 9780306406157",
    );
    const one = within(rowOf("Eine EAN"));
    expect(one.getByText("4006381333931")).toBeTruthy();
    expect(one.queryByText(/^\+/)).toBeNull();
    expect(within(rowOf("Keine EAN")).getByText("–")).toBeTruthy();
  });
});

describe("Auswertung page: grouped valuations", () => {
  const grouped = () => ({
    ...evaluationRow(1, "Kerzen Stumpen rot", "Dekowelt", 2.5, 4.2, "valuation", 10, 12),
    valuations: [group(4.2, false, 9), group(3.5, true, 3)],
  });

  it("lists one sub-row per valuation under the article row", async () => {
    serve({ rows: [grouped()], matchCount: 1, totalCount: 1 });
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    const head = rowOf("Kerzen Stumpen rot");
    // The article row keeps the article, the stock and the difference; its Wert cell is empty and its Gezählt cell holds
    // the sum of the counts (9 + 3) in bold.
    expect(within(head).queryByText("Bewertung")).toBeNull();
    expect(within(head).queryByText("4,20 €")).toBeNull();
    expect(within(head).getByText("10")).toBeTruthy();
    const sum = within(head).getByText("12");
    expect(sum.tagName).toBe("TD");
    expect(sum.className).toContain("total");
    const first = head.nextElementSibling as HTMLElement;
    const second = first.nextElementSibling as HTMLElement;
    // No sum row: the group ends with its last valuation.
    expect(second.nextElementSibling).toBeNull();
    // Sub-row 1: the default valuation, 9 counted.
    expect(within(first).getByText("Bewertung")).toBeTruthy();
    expect(within(first).getByText("4,20 €")).toBeTruthy();
    expect(within(first).getByText("9")).toBeTruthy();
    expect(within(first).getByText("Kerzen Stumpen rot, Bewertung 1 von 2")).toBeTruthy();
    // Sub-row 2: the adjusted valuation, 3 counted; the pill precedes the amount in the same cell.
    const pill = within(second).getByText("angepasst");
    const amount = within(second).getByText("3,50 €");
    expect(pill.parentElement).toBe(amount.parentElement);
    expect(pill.compareDocumentPosition(amount) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(within(second).getByText("3")).toBeTruthy();
    expect(within(second).getByText("Kerzen Stumpen rot, Bewertung 2 von 2")).toBeTruthy();
    expect(within(second).queryByText("Dekowelt")).toBeNull();
    expect(screen.queryByText(/gezählt gesamt/)).toBeNull();
    expect(screen.getAllByRole("row")).toHaveLength(1 + 1 + 1 + 2); // header, filter row, article, 2 sub-rows
  });

  it("shows a single adjusted valuation in the Wert cell without sub-rows", async () => {
    const row = {
      ...evaluationRow(1, "Kerzen Stumpen rot", "Dekowelt", 2.5, 4.2, "valuation", 10, 3),
      valuations: [group(3.5, true, 3)],
    };
    serve({ rows: [row], matchCount: 1, totalCount: 1 });
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    const head = within(rowOf("Kerzen Stumpen rot"));
    expect(head.getByText("angepasst")).toBeTruthy();
    expect(head.getByText("3,50 €")).toBeTruthy();
    expect(head.queryByText("Bewertung")).toBeNull();
    expect(screen.getAllByRole("row")).toHaveLength(3);
  });

  it("shows a single default valuation as before, without sub-rows", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(screen.queryByText(/Bewertung 1 von/)).toBeNull();
    expect(within(rowOf("Kerzen Stumpen rot")).getByText("Bewertung")).toBeTruthy();
    expect(screen.getAllByRole("row")).toHaveLength(2 + 4);
  });

  it("has no accessibility violations with sub-rows", async () => {
    serve({ rows: [grouped()], matchCount: 1, totalCount: 1 });
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

// Contract (specs/008-list-sorting/contracts/ui-routes.md): a sort button follows each column filter of the evaluation;
// it cycles ascending, descending, off and sends `sort` and `dir`; the active header has `aria-sort`; the view toggle keeps
// the sort; the stacked phone filters show the buttons beside their fields; booked runs name the columns of their headers.
const sortButton = (column: string) =>
  screen.getByRole("button", {
    name: new RegExp(
      `^(Nach ${column} (auf|ab)steigend sortieren|Sortierung nach ${column} aufheben)$`,
    ),
  });
const lastQuery = () => evaluationQueries().at(-1)!;

describe("Auswertung page: sorting (feature 008)", () => {
  it("has a sort button for each filtered column", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    for (const column of ["Artikel", "Lieferant", "Wert", "Bestand", "Gezählt", "Differenz"]) {
      expect(sortButton(column)).toBeTruthy();
    }
    expect(screen.getAllByRole("button", { name: /sortier/i })).toHaveLength(6);
  });

  it("puts one button beside the field of a range", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    const field = screen.getByRole("button", { name: /^Filter Bestand/ });
    expect(field.closest("td")?.contains(sortButton("Bestand"))).toBe(true);
    expect(sortButton("Bestand").parentElement?.contains(field)).toBe(true);
    expect(
      screen
        .getByRole("combobox", { name: /^Filter Lieferant/ })
        .closest("td")
        ?.contains(sortButton("Lieferant")),
    ).toBe(true);
  });

  it("cycles ascending, descending, off and sends sort and dir", async () => {
    serve();
    const router = renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(sortButton("Differenz"));
    await waitFor(() => expect(lastQuery().get("sort")).toBe("difference"));
    expect(lastQuery().get("dir")).toBe("asc");
    expect(searchOf(router)).toContain("sort=difference");

    await userEvent.click(sortButton("Differenz"));
    await waitFor(() => expect(lastQuery().get("dir")).toBe("desc"));

    await userEvent.click(sortButton("Differenz"));
    await waitFor(() => expect(lastQuery().has("sort")).toBe(false));
    expect(searchOf(router)).not.toContain("sort=");
  });

  it("marks the sorted header with aria-sort and replaces the sort of another column", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(sortButton("Lieferant"));
    await userEvent.click(sortButton("Gezählt"));
    await waitFor(() => expect(lastQuery().get("sort")).toBe("counted"));

    const sorted = within(table())
      .getAllByRole("columnheader")
      .filter((header) => header.getAttribute("aria-sort"));
    expect(sorted.map(text)).toEqual(["Gezählt"]);
    expect(sorted[0]!.getAttribute("aria-sort")).toBe("ascending");
  });

  it("keeps the sort when the view changes and when the filters are reset", async () => {
    serve();
    const router = renderAt(`${PATH}?sort=stock&dir=desc&article=Kerze`, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(
      within(viewGroup()).getByRole("radio", { name: "Nur Differenzen anzeigen" }),
    );
    await waitFor(() => expect(lastQuery().get("view")).toBe("differences"));
    expect(lastQuery().get("sort")).toBe("stock");
    expect(lastQuery().get("dir")).toBe("desc");

    await userEvent.click(screen.getByRole("button", { name: "Filter zurücksetzen" }));
    await waitFor(() => expect(searchOf(router)).not.toContain("article="));
    expect(searchOf(router)).toContain("sort=stock");
  });

  it("restores the sort from the address and ignores an unknown one", async () => {
    serve();
    renderAt(`${PATH}?sort=value&dir=desc`, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(lastQuery().get("sort")).toBe("value");
    expect(sortButton("Wert").getAttribute("title")).toBe("Sortierung nach Wert aufheben");
  });

  it("ignores an unknown sort in the address", async () => {
    serve();
    renderAt(`${PATH}?sort=nope`, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");
    expect(lastQuery().has("sort")).toBe(false);
  });

  it("announces the new sort once the list has reloaded", async () => {
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(sortButton("Artikel"));
    await screen.findByText("Sortiert nach Artikel, aufsteigend.");
    await userEvent.click(sortButton("Artikel"));
    await screen.findByText("Sortiert nach Artikel, absteigend.");
    await userEvent.click(sortButton("Artikel"));
    await screen.findByText("Sortierung aufgehoben.");
  });

  it("names the columns of a booked run after its headers", async () => {
    serve(
      { frozen: true },
      runOf({ status: "booked", booked: stamp, movement: null, cutoffPassed: true }),
    );
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    expect(sortButton("Bestand alt")).toBeTruthy();
    expect(sortButton("Bestand neu")).toBeTruthy();
    expect(sortButton("Korrektur")).toBeTruthy();
  });

  it("shows the buttons beside their fields in the stacked phone filters", async () => {
    setViewport(true);
    serve();
    renderAt(PATH, inventoryUser);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: "Filter" }));
    for (const column of ["Artikel", "Lieferant", "Wert", "Bestand", "Gezählt", "Differenz"]) {
      expect(sortButton(column)).toBeTruthy();
    }
    const label = screen.getByText("Lieferant", { selector: "label" });
    expect(label.parentElement?.contains(sortButton("Lieferant"))).toBe(true);
  });
});
