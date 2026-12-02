// The checkout's search dialog (`compact`): no purchase price filters or columns, no status column, and the
// deactivated rows keep their "Deaktiviert" badge in the name cell.
import { screen, within } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import userEvent from "@testing-library/user-event";
import { ArticleSearchDialog } from "../../../src/sections/articles/ArticleSearchDialog";
import type { Article } from "../../../src/sections/articles/types";
import { renderWithAuth, servePos } from "../pos/posTestUtils";
import { setViewport } from "../shellTestUtils";

let onPick: ReturnType<typeof vi.fn<(article: Article) => void>>;
let onClose: ReturnType<typeof vi.fn<() => void>>;
let fetchMock: ReturnType<typeof servePos>;

function renderCompact(initial?: { q?: string }) {
  return renderWithAuth(
    <MemoryRouter initialEntries={["/kassa/0195f6a0-0000-7000-8000-000000000001"]}>
      <ArticleSearchDialog
        initial={initial}
        compact
        pickActiveOnly
        onPick={onPick}
        onClose={onClose}
      />
    </MemoryRouter>,
  );
}

const searches = () =>
  fetchMock.mock.calls
    .map(([url]) => String(url))
    .filter((url) => url.startsWith("/api/articles?"));

const headers = () => screen.getAllByRole("columnheader").map((header) => header.textContent);

beforeEach(() => {
  setViewport(false);
  onPick = vi.fn<(article: Article) => void>();
  onClose = vi.fn<() => void>();
  fetchMock = servePos();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("article search dialog in the compact checkout layout", () => {
  it("offers no purchase price, status, stock or location filters, but the selling price range", async () => {
    renderCompact();

    expect(screen.queryByRole("textbox", { name: "EK von" })).toBeNull();
    expect(screen.queryByRole("textbox", { name: "EK bis" })).toBeNull();
    expect(screen.getByRole("textbox", { name: "VK von" })).toBeTruthy();
    expect(screen.getByRole("textbox", { name: "VK bis" })).toBeTruthy();
    expect(screen.queryByRole("radiogroup", { name: "Status" })).toBeNull();
    expect(screen.queryByRole("radiogroup", { name: "Bestand" })).toBeNull();
    expect(screen.queryByText("Lagerort")).toBeNull();
  });

  it("puts the EAN beside the name and the vendor article number after the vendor and category", async () => {
    renderCompact();

    const inputs = screen.getAllByRole("textbox") as HTMLInputElement[];
    expect(inputs.map((input) => input.labels?.[0]?.textContent)).toEqual([
      "Name enthält",
      "EAN",
      "Herstellerartikelnummer",
      "VK von",
      "VK bis",
    ]);
  });

  it("shows no EK netto and no Status column; the name column comes first", async () => {
    const user = userEvent.setup();
    renderCompact({ q: "Kerze" });
    await screen.findByText("2 Artikel gefunden");

    const names = headers();
    expect(names).not.toContain("EK netto");
    expect(names).not.toContain("Status");
    expect(names).toContain("VK brutto");
    expect(names[0]).toBe("Name");

    // A deactivated row keeps its badge in the name cell, and its Auswählen stays disabled.
    const deactivated = screen.getByRole("row", { name: /Restposten Kerze/ });
    expect(within(deactivated).getByText("Deaktiviert")).toBeTruthy();
    expect(within(deactivated).getByRole("button", { name: "Auswählen" })).toHaveProperty(
      "disabled",
      true,
    );
    await user.click(
      within(screen.getByRole("row", { name: /Stumpenkerze rot/ })).getByRole("button", {
        name: "Auswählen",
      }),
    );
    expect(onPick).toHaveBeenCalledTimes(1);
  });

  it("picks with a named icon button (no visible text, a tooltip with the same name)", async () => {
    renderCompact({ q: "Kerze" });
    await screen.findByText("2 Artikel gefunden");

    const row = screen.getByRole("row", { name: /Stumpenkerze rot/ });
    const pick = within(row).getByRole("button", { name: "Auswählen" });
    expect(pick.textContent).toBe("");
    expect(pick.getAttribute("title")).toBe("Auswählen");
    expect(pick.querySelector("svg")?.getAttribute("aria-hidden")).toBe("true");
    expect(pick.hasAttribute("disabled")).toBe(false);

    // A deactivated row keeps the disabled icon button.
    const deactivated = within(screen.getByRole("row", { name: /Restposten Kerze/ })).getByRole(
      "button",
      { name: "Auswählen" },
    );
    expect(deactivated.hasAttribute("disabled")).toBe(true);
  });

  it("never sends a purchase price, status, stock or location criterion", async () => {
    const user = userEvent.setup();
    renderCompact({ q: "Kerze" });
    await screen.findByText("2 Artikel gefunden");

    await user.type(screen.getByRole("textbox", { name: "VK von" }), "5");
    await user.click(screen.getByRole("button", { name: "Suchen" }));
    await screen.findByText("2 Artikel gefunden");
    expect(searches().length).toBeGreaterThan(0);
    for (const url of searches()) {
      expect(url).toContain("name=Kerze");
      expect(url).not.toMatch(/buyingPrice/);
      expect(url).not.toMatch(/[?&](stock|stockLocationId)=/);
      expect(url).toMatch(/[?&]status=all/);
    }
    // The submitted search carries the selling price from the form.
    expect(searches().at(-1)).toContain("sellingPriceFrom=5");
  });
});
