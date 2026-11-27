import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { LabelPrintDialog } from "../../../src/sections/labels/LabelPrintDialog";
import { BulkLabelPrintDialog } from "../../../src/sections/labels/BulkLabelPrintDialog";
import {
  RESTORE_MS,
  readPrintDialog,
  rememberPrintDialog,
} from "../../../src/sections/labels/printDialogRestore";
import { setViewport } from "../shellTestUtils";
import { json } from "../detailsTestUtils";
import { AuthWrapper, KASSE, LAGER } from "../labels/labelTestUtils";

// Contract (ui-routes.md "Print dialogs (changed)"): "Druckerstatus" links to /drucker/{selected id} next to the field and
// in the printer's error messages; the dialog's entries are kept in session storage for 10 minutes and restored when the
// User returns to the page.

const ID = "0195f6a0-0000-7000-8000-000000000001";
const EAN = "4006381333931";

const article = {
  id: ID,
  name: "Stumpenkerze rot",
  manufacturerNumber: "HK-1042",
  sellingPrice: 9.9,
  buyingPrice: 3.98,
  isActive: true,
  eans: [{ ean: EAN, isCustom: false, isMain: true }],
  etag: '"1"',
};

const fetchMock = vi.fn();

/** The kept entry of a dialog, without changing storage. */
const peekOrNull = (kind: "article" | "bulk", target: string) => readPrintDialog(kind, target);

function serve(printResponse?: () => Response) {
  fetchMock.mockImplementation((url: string) => {
    if (url === "/api/printers") return Promise.resolve(json(200, [KASSE, LAGER]));
    if (url === `/api/articles/${ID}`) return Promise.resolve(json(200, article, { ETag: '"1"' }));
    if (url === "/api/label-prints")
      return Promise.resolve(
        printResponse?.() ?? json(200, { outcome: "sent", articleCount: 1, labelCount: 1 }),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

beforeEach(() => {
  setViewport(false);
  vi.stubGlobal("fetch", fetchMock);
  window.sessionStorage.clear();
});
afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  window.sessionStorage.clear();
});

const quantityDialog = (restoring = false) => (
  <LabelPrintDialog
    articleId={ID}
    prefill={1}
    restoring={restoring}
    onClose={() => {}}
    onPrinted={() => {}}
  />
);

describe("print dialog entries kept for the printer page", () => {
  it("keeps the typed count and the printer when Druckerstatus is followed", async () => {
    serve();
    render(quantityDialog(), { wrapper: AuthWrapper });
    await screen.findByText("Stumpenkerze rot");
    await waitFor(() =>
      expect(screen.getByRole("combobox", { name: /Drucker/ }).textContent).toContain("Kasse"),
    );
    const field = screen.getByRole("textbox", { name: "Anzahl Etiketten" });
    await userEvent.clear(field);
    await userEvent.type(field, "4");

    const link = screen.getByRole("link", { name: "Druckerstatus" });
    expect(link.getAttribute("href")).toBe(`/drucker/${KASSE.id}`);
    await userEvent.click(link);

    expect(peekOrNull("article", ID)).toMatchObject({ value: "4", printerId: KASSE.id });
  });

  it("restores the count and the printer on return", async () => {
    serve();
    rememberPrintDialog({ kind: "article", target: ID, value: "4", printerId: LAGER.id });
    render(quantityDialog(true), { wrapper: AuthWrapper });

    await screen.findByText("Stumpenkerze rot");
    expect(screen.getByRole("textbox", { name: "Anzahl Etiketten" })).toHaveProperty("value", "4");
    await waitFor(() =>
      expect(screen.getByRole("combobox", { name: /Drucker/ }).textContent).toContain("Lager"),
    );
    // Taken once: the entry is gone afterwards.
    expect(peekOrNull("article", ID)).toBeNull();
  });

  it("does not restore an entry older than 10 minutes", async () => {
    serve();
    rememberPrintDialog(
      { kind: "article", target: ID, value: "4", printerId: LAGER.id },
      Date.now() - RESTORE_MS - 1000,
    );
    render(quantityDialog(true), { wrapper: AuthWrapper });

    await screen.findByText("Stumpenkerze rot");
    expect(screen.getByRole("textbox", { name: "Anzahl Etiketten" })).toHaveProperty("value", "1");
  });

  it("offers Druckerstatus in a print error that names the printer and keeps the entries", async () => {
    serve(() => json(409, { status: 409, code: "printerUnavailable", printerStatus: "paused" }));
    render(quantityDialog(), { wrapper: AuthWrapper });
    await screen.findByText("Stumpenkerze rot");
    await waitFor(() =>
      expect(screen.getByRole("combobox", { name: /Drucker/ }).textContent).toContain("Kasse"),
    );
    await userEvent.click(screen.getByRole("button", { name: "Drucken" }));

    const alert = await screen.findByRole("alert");
    expect(within(alert).getByText("„Kasse“ ist pausiert.")).toBeTruthy();
    await userEvent.click(within(alert).getByRole("link", { name: "Druckerstatus" }));
    expect(peekOrNull("article", ID)).toMatchObject({ value: "1", printerId: KASSE.id });
  });
});

describe("bulk print dialog entries kept for the printer page", () => {
  it("restores the counts and the printer of the page", async () => {
    serve();
    const line = {
      id: "line-1",
      articleId: ID,
      articleName: "Stumpenkerze rot",
      quantity: 2,
      mainEan: EAN,
    };
    rememberPrintDialog({
      kind: "bulk",
      target: "/",
      values: { "line-1": "7" },
      printerId: LAGER.id,
    });
    render(
      <BulkLabelPrintDialog lines={[line]} restoring onClose={() => {}} onPrinted={() => {}} />,
      { wrapper: AuthWrapper },
    );

    expect(
      await screen.findByRole("textbox", { name: "Etiketten für „Stumpenkerze rot“" }),
    ).toHaveProperty("value", "7");
    await waitFor(() =>
      expect(screen.getByRole("combobox", { name: /Drucker/ }).textContent).toContain("Lager"),
    );
  });
});
