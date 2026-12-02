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
  it("offers no purchase price filters, but the selling price range", async () => {
    renderCompact();

    expect(screen.queryByRole("textbox", { name: "EK von" })).toBeNull();
    expect(screen.queryByRole("textbox", { name: "EK bis" })).toBeNull();
    expect(screen.getByRole("textbox", { name: "VK von" })).toBeTruthy();
    expect(screen.getByRole("textbox", { name: "VK bis" })).toBeTruthy();
    expect(screen.getByRole("radiogroup", { name: "Status" })).toBeTruthy();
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

  it("never sends a purchase price criterion", async () => {
    const user = userEvent.setup();
    renderCompact({ q: "Kerze" });
    await screen.findByText("2 Artikel gefunden");

    await user.click(screen.getByRole("button", { name: "Suchen" }));
    expect(searches().length).toBeGreaterThan(0);
    for (const url of searches()) {
      expect(url).not.toMatch(/buyingPrice/);
    }
  });
});
