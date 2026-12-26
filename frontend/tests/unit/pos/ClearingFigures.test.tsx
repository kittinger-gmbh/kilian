// Contract: specs/017-kommissionsware/contracts/ui-routes.md "Tagesabschluss, transaction details, day report"; tasks T070
// (feature 017, US5, research R6). Amounts on a Verrechnungskonto are no turnover, but were paid: they have their own row,
// and nothing changes on a day without them.
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { MemoryRouter } from "react-router";
import { describe, expect, it } from "vitest";
import { DayCalculation } from "../../../src/sections/pos/DayCalculation";
import {
  ReceiptsCollapsible,
  TaxTotalsCollapsible,
} from "../../../src/sections/pos/DayClosingTables";
import type { DayFigures, RegisterOverview } from "../../../src/sections/pos/types";
import { figuresOf, overviewOf } from "./closingTestUtils";
import { REGISTER_ID, eur } from "./posTestUtils";

const LABEL = "Verrechnung (ohne USt)";

/** A day with 12,00 € at 20 % and `clearing` € on a Verrechnungskonto, all cash (data-model: turnover without clearing). */
function figures(clearing: number | null, patch: Partial<DayFigures> = {}): DayFigures {
  const paid = 12 + (clearing ?? 0);
  return {
    ...figuresOf(100 + paid, 2),
    salesCount: 1,
    grossTurnover: 12,
    salesGross: 12,
    clearingTotal: clearing,
    cashTurnover: paid,
    taxTotals: [{ taxRate: 20, gross: 12, net: 10, tax: 2 }],
    ...patch,
  };
}

function calculationRows(value: DayFigures): string[] {
  render(<DayCalculation figures={value} depositCount={0} withdrawalCount={0} />);
  return within(screen.getByRole("table"))
    .getAllByRole("row")
    .map((row) => row.textContent ?? "");
}

describe("calculation of the Soll-Kassastand", () => {
  it("adds the Verrechnung row after the Stornos and includes it in the Barumsatz", () => {
    expect(calculationRows(figures(5))).toEqual([
      `Umsatz brutto (1)${eur(12)}`,
      `−Stornos (0)${eur(0)}`,
      `+${LABEL}${eur(5)}`,
      `=Barumsatz${eur(17)}`,
      `+Anfangsbestand${eur(100)}`,
      `+Einlagen (0)${eur(0)}`,
      `−Entnahmen (0)${eur(0)}`,
      `=Soll-Kassastand${eur(117)}`,
    ]);
  });

  it("subtracts a negative amount (returns and cancellations)", () => {
    const rows = calculationRows(figures(-5));
    expect(rows[2]).toBe(`−${LABEL}${eur(5)}`);
    expect(rows[3]).toBe(`=Barumsatz${eur(7)}`);
  });

  it("shows the row with 0,00 € when the lines of the day add up to nothing", () => {
    expect(calculationRows(figures(0))[2]).toBe(`+${LABEL}${eur(0)}`);
  });

  it("keeps the card payments after the row", () => {
    const rows = calculationRows(figures(5, { cardTurnover: 10, cashTurnover: 7 }));
    expect(rows.slice(2, 5)).toEqual([
      `+${LABEL}${eur(5)}`,
      expect.stringContaining("Kartenzahlungen"),
      `=Barumsatz${eur(7)}`,
    ]);
  });

  it("has no row on a day without such amounts", () => {
    const rows = calculationRows(figures(null));
    expect(rows.join()).not.toContain("Verrechnung");
    expect(rows[2]).toBe(`=Barumsatz${eur(12)}`);
  });
});

async function taxRows(value: DayFigures): Promise<string[][]> {
  render(<TaxTotalsCollapsible figures={value} />);
  await userEvent.setup().click(screen.getByRole("button", { name: "Umsatz nach Steuersatz" }));
  return within(screen.getByRole("table", { name: "Umsatz nach Steuersatz" }))
    .getAllByRole("row")
    .slice(1)
    .map((row) =>
      within(row)
        .getAllByRole("cell")
        .map((cell) => cell.textContent ?? ""),
    );
}

describe("tax table of the day", () => {
  it("has its own row without net and tax, next to the 0 % row", async () => {
    const rows = await taxRows(
      figures(5, {
        taxTotals: [
          { taxRate: 20, gross: 12, net: 10, tax: 2 },
          { taxRate: 0, gross: 3, net: 3, tax: 0 },
        ],
      }),
    );
    expect(rows).toHaveLength(3);
    expect(rows[1]).toEqual(["0 %", eur(3), eur(3), eur(0)]);
    expect(rows[2]).toEqual([LABEL, eur(5), "–", "–"]);
  });

  it("shows only the Verrechnung row on a day without taxed amounts", async () => {
    const rows = await taxRows(figures(-5, { taxTotals: [] }));
    expect(rows).toEqual([[LABEL, eur(-5), "–", "–"]]);
  });

  it("is unchanged on a day without such amounts", async () => {
    expect(await taxRows(figures(null))).toEqual([["20 %", eur(12), eur(10), eur(2)]]);
  });
});

async function footerAmount(value: DayFigures): Promise<string> {
  const overview: RegisterOverview = {
    ...overviewOf(),
    transactions: [
      {
        id: "0195f6a0-0000-7000-8000-000000000a01",
        number: 1,
        kind: "sale",
        recordedAt: new Date(2026, 10, 14, 9, 0).toISOString(),
        recordedBy: "Erika Muster",
        amount: 17,
        balanceAfter: 117,
        reason: null,
        lineCount: 2,
        cancelledBy: null,
        cancels: null,
        paymentMethod: "cash",
        print: { status: "printed", copies: 0 },
      },
    ],
    totalCount: 1,
  };
  render(
    <MemoryRouter>
      <ReceiptsCollapsible
        registerId={REGISTER_ID}
        overview={overview}
        figures={value}
        pageCount={1}
        onPageChange={() => undefined}
        onPrint={() => undefined}
        defaultOpen
      />
    </MemoryRouter>,
  );
  const footer = screen.getByRole("table", { name: "Belege" }).querySelector("tfoot")!;
  return within(footer).getAllByRole("cell")[0]!.textContent ?? "";
}

describe("footer of Belege", () => {
  it("adds turnover and Verrechnung, because the rows contain both", async () => {
    expect(await footerAmount(figures(5))).toBe(eur(17));
  });

  it("adds a negative amount", async () => {
    expect(await footerAmount(figures(-5))).toBe(eur(7));
  });

  it("is the turnover on a day without such amounts", async () => {
    expect(await footerAmount(figures(null))).toBe(eur(12));
  });

  it("has no axe violations with the Verrechnung rows", async () => {
    const { container } = render(
      <>
        <DayCalculation figures={figures(5)} depositCount={0} withdrawalCount={0} />
        <TaxTotalsCollapsible figures={figures(5)} />
      </>,
    );
    await userEvent.setup().click(screen.getByRole("button", { name: "Umsatz nach Steuersatz" }));
    expect((await axe(container)).violations).toEqual([]);
  });
});
