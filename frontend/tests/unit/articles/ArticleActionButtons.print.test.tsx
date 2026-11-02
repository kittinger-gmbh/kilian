import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, at, json, renderAt } from "../detailsTestUtils";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Article details page", "Shared"):
//   - a RowActionButton with the printer icon, tone info, named "Etiketten drucken für „{name}“", placed
//     before the edit action; it opens the quantity dialog with prefill 1;
//   - without a main EAN it is disabled (aria-disabled, focusable) with the reason as description, and the
//     muted hint "Für Etiketten wird eine EAN benötigt." appears under the action row;
//   - hidden for a user without `labels.print` (FR-016a).
// Tested through the details route, which renders ArticleActionButtons in the page header.

const id = "0195f6a0-0000-7000-8000-000000000001";
const vendorId = "00000000-0000-0000-0000-0000000000a1";
const categoryId = "00000000-0000-0000-0000-0000000000c2";
const NAME = "Stumpenkerze rot";
const EAN = "4006381333931";
const PRINT_LABEL = "Etiketten drucken für „Stumpenkerze rot“";
const EDIT_LABEL = "Stumpenkerze rot bearbeiten";
const NO_EAN_HINT = "Für Etiketten wird eine EAN benötigt.";
const path = `/artikelverwaltung/artikel/${id}`;

const article = (eans: { ean: string; isCustom: boolean; isMain: boolean }[]) => ({
  id,
  name: NAME,
  manufacturerNumber: "HK-1042",
  vendor: { id: vendorId, name: "Dekowelt", isActive: true },
  category: { id: categoryId, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 9.9,
  isActive: true,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans,
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
});

const printer: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "articles.edit",
    "labels.print",
  ] as CurrentUser["permissions"],
};

const withoutPrinting: CurrentUser = {
  ...printer,
  permissions: printer.permissions.filter((p) => p !== "labels.print"),
};

const fetchMock = vi.fn();

function serve(eans: { ean: string; isCustom: boolean; isMain: boolean }[]) {
  fetchMock.mockImplementation((url: string) => {
    if (url === `/api/articles/${id}`)
      return Promise.resolve(json(200, article(eans), { ETag: '"2"' }));
    if (url === `/api/articles/${id}/history`) return Promise.resolve(json(200, []));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const withEan = [{ ean: EAN, isCustom: false, isMain: true }];

describe("ArticleActionButtons: print action", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the printer action with the info tone before the edit action", async () => {
    serve(withEan);
    renderAt(path, printer);

    const print = await screen.findByRole("button", { name: PRINT_LABEL });
    const edit = screen.getByRole("link", { name: EDIT_LABEL });

    expect(print.getAttribute("data-tone")).toBe("info");
    expect(print.querySelector("svg")).not.toBeNull();
    expect(print.compareDocumentPosition(edit) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("opens the quantity dialog with the count prefilled to 1", async () => {
    serve(withEan);
    renderAt(path, printer);

    await userEvent.click(await screen.findByRole("button", { name: PRINT_LABEL }));

    const dialog = await screen.findByRole("dialog", { name: "Etiketten drucken" });
    expect(dialog).toBeTruthy();
    const count = screen.getByRole("textbox", { name: "Anzahl Etiketten" }) as HTMLInputElement;
    expect(count.value).toBe("1");
  });

  it("without a main EAN is disabled, names the reason and shows the hint", async () => {
    serve([]);
    renderAt(path, printer);

    const print = await screen.findByRole("button", { name: PRINT_LABEL });

    expect(print.getAttribute("aria-disabled")).toBe("true");
    const describedBy = print.getAttribute("aria-describedby");
    expect(describedBy).not.toBeNull();
    expect(document.getElementById(describedBy!)?.textContent).toBe(NO_EAN_HINT);
    expect(screen.getAllByText(NO_EAN_HINT).length).toBeGreaterThan(0);

    await userEvent.click(print);
    expect(screen.queryByRole("dialog", { name: "Etiketten drucken" })).toBeNull();
  });

  it("is hidden without labels.print", async () => {
    serve(withEan);
    renderAt(path, withoutPrinting);

    await screen.findByRole("link", { name: EDIT_LABEL });
    expect(screen.queryByRole("button", { name: PRINT_LABEL })).toBeNull();
  });

  it("has no accessibility violations", async () => {
    serve(withEan);
    renderAt(path, printer);

    await screen.findByRole("button", { name: PRINT_LABEL });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
