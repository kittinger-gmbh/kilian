// Feature 017 (FR-044, research R11): the customer's default discount and a commission article picked with the
// "Kommissionsware" button. The article's eligibility covers the flag of its subcategory and of Kommissionsware itself.
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import { CARD_ERIKA, ERIKA, serveTill } from "./customerTestUtils";
import { REGISTER_ID, json, renderRoutes, saleRequests, setLayout } from "./posTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";

const GROUPS = [
  {
    id: "00000000-0000-0000-0000-00000000f001",
    name: "Karten",
    articles: [
      {
        id: "0195f6a0-0000-7000-8000-00000000f101",
        name: "Karten ohne Rabatt",
        sellingPrice: 3.5,
        customerDiscountEligible: false,
      },
      {
        id: "0195f6a0-0000-7000-8000-00000000f103",
        name: "Karten mit Rabatt",
        sellingPrice: 10,
        customerDiscountEligible: true,
      },
    ],
  },
];

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("customer default discount on commission articles", () => {
  it("leaves an excluded article without discount and discounts an eligible one", async () => {
    setLayout(true);
    const base = serveTill({ card: () => json(200, ERIKA) });
    const fetchMock = vi.fn((url: string, init?: RequestInit) =>
      new URL(url, "http://localhost").pathname === "/api/pos/commission-articles"
        ? Promise.resolve(json(200, GROUPS))
        : base(url, init),
    );
    vi.stubGlobal("fetch", fetchMock);
    const user = userEvent.setup();
    renderRoutes(
      [
        {
          path: "/kassa/:id",
          element: (
            <main>
              <SalePage />
            </main>
          ),
        },
      ],
      `/kassa/${REGISTER_ID}`,
    );
    const scanField = await screen.findByRole("textbox", { name: SCAN_LABEL });
    await user.type(scanField, `${CARD_ERIKA}{Enter}`);
    await screen.findByText("Erika Muster");

    for (const name of ["Karten ohne Rabatt", "Karten mit Rabatt"]) {
      await user.click(screen.getByRole("button", { name: "Kommissionsware" }));
      await user.click(await screen.findByRole("button", { name: /^Karten\s*2 Artikel$/ }));
      await user.click(screen.getByRole("button", { name: `„${name}“ hinzufügen` }));
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    }
    await user.click(screen.getByRole("button", { name: "Bezahlen" }));
    await user.click(screen.getByRole("button", { name: "Verkauf abschließen" }));
    await waitFor(() => expect(saleRequests(fetchMock)).toHaveLength(1));

    const [excluded, eligible] = saleRequests(fetchMock)[0]!.lines as unknown as Record<
      string,
      unknown
    >[];
    expect(excluded).toMatchObject({ customerDiscountEligible: false, lineDiscount: 0 });
    expect(excluded).not.toHaveProperty("lineDiscountPercent");
    expect(eligible).toMatchObject({ lineDiscountPercent: 10, lineDiscountSource: "customer" });
  });
});
