import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { ArticleLookupField } from "../../../src/sections/stock/ArticleLookupField";
import type { ArticleLookupResult, LookupArticle } from "../../../src/sections/stock/types";
import { setViewport } from "../shellTestUtils";
import {
  CANDLE,
  CANDLE_EAN,
  OTHER_VENDOR_ARTICLE,
  PAPER,
  emptyText,
  noHit,
} from "./lookupFixtures";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Movement editor", item 3, and "Dialogs"):
//   - label "Artikel suchen (EAN, Artikelnummer oder Name)", button "Suchen"; Enter starts the lookup and
//     never submits the surrounding form.
//   - an EAN hit adds the article (`onAdd`) and clears the field; text hits open the preview dialog.
//   - no hit: delivery → create prompt (`onCreate` with the EAN or the name); transfer/correction → inline
//     "Kein Artikel gefunden.".
//   - an EAN of another vendor's article → inline error naming the article (link, new tab), no prompt.

beforeEach(() => setViewport(false));

function renderField(
  overrides: Partial<{
    onLookup: (input: string) => Promise<ArticleLookupResult>;
    onAdd: (article: LookupArticle) => void;
    onCreate: (prefill: { ean?: string; name?: string }) => void;
    disabledReason: string;
    stockOf: "total" | "location";
  }> = {},
) {
  const props = {
    onLookup: vi.fn(async () => emptyText),
    onAdd: vi.fn(),
    onCreate: vi.fn(),
    stockOf: "total" as const,
    ...overrides,
  };
  const submit = vi.fn((event: React.FormEvent) => event.preventDefault());
  const view = render(
    <form onSubmit={submit}>
      <ArticleLookupField {...props} vendorName="Dekowelt" />
    </form>,
  );
  const input = screen.getByRole("textbox", { name: t("stock.lookup.label") });
  return { ...view, props, submit, input };
}

describe("ArticleLookupField", () => {
  it("starts the lookup on Enter and never submits the surrounding form", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input, submit } = renderField({ onLookup, onCreate: undefined });

    await userEvent.type(input, "Kerze{Enter}");

    await waitFor(() => expect(onLookup).toHaveBeenCalledWith("Kerze"));
    expect(submit).not.toHaveBeenCalled();
  });

  it("the search button runs the same lookup", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input } = renderField({ onLookup, onCreate: undefined });

    await userEvent.type(input, "Kerze");
    await userEvent.click(screen.getByRole("button", { name: t("stock.lookup.button") }));

    await waitFor(() => expect(onLookup).toHaveBeenCalledWith("Kerze"));
  });

  it("an EAN hit adds the article and clears the field", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "ean",
      match: CANDLE,
    }));
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    await waitFor(() => expect(props.onAdd).toHaveBeenCalledWith(CANDLE));
    expect((input as HTMLInputElement).value).toBe("");
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("text hits open the preview dialog and add nothing yet", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "text",
      matches: [CANDLE, PAPER],
      matchCount: 2,
    }));
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, "Kerze{Enter}");

    expect(
      await screen.findByRole("dialog", { name: t("stock.preview.title", { input: "Kerze" }) }),
    ).toBeTruthy();
    expect(props.onAdd).not.toHaveBeenCalled();
  });

  it("a delivery without a hit offers the create prompt for the EAN", async () => {
    const onLookup = vi.fn(async () => noHit);
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.create.confirm") }));
    expect(props.onCreate).toHaveBeenCalledWith({ ean: CANDLE_EAN });
  });

  it("a delivery without a text hit offers the create prompt for the name", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, "Kerze{Enter}");

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.create.confirm") }));
    expect(props.onCreate).toHaveBeenCalledWith({ name: "Kerze" });
  });

  it("without a create option (transfer, correction) a miss is shown inline", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input } = renderField({ onLookup, onCreate: undefined });

    await userEvent.type(input, "Kerze{Enter}");

    expect(await screen.findByText(t("stock.lookup.none"))).toBeTruthy();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("an EAN of another vendor's article is an inline error with a link and no create prompt", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "ean",
      otherVendor: OTHER_VENDOR_ARTICLE,
    }));
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    const alert = await screen.findByRole("alert");
    expect(alert.textContent ?? "").toContain(
      t("stock.lookup.otherVendor", { ean: CANDLE_EAN, name: CANDLE.name, vendor: "Papierhaus" }),
    );
    const link = within(alert).getByRole("link", { name: CANDLE.name });
    expect(link.getAttribute("href")).toBe(`/artikelverwaltung/artikel/${CANDLE.id}`);
    expect(link.getAttribute("target")).toBe("_blank");
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(props.onAdd).not.toHaveBeenCalled();
  });

  it("a disabled field says why it is disabled", () => {
    const { input } = renderField({ disabledReason: t("stock.delivery.incompleteHint") });

    expect((input as HTMLInputElement).disabled).toBe(true);
    expect(screen.getByText(t("stock.delivery.incompleteHint"))).toBeTruthy();
  });

  it("shows a failed lookup inline", async () => {
    const onLookup = vi.fn(async () => {
      throw new Error("offline");
    });
    const { input } = renderField({ onLookup });

    await userEvent.type(input, "Kerze{Enter}");

    expect((await screen.findByRole("alert")).textContent ?? "").toContain(
      t("stock.lookup.failed"),
    );
  });

  it("has no accessibility violations", async () => {
    const { container } = renderField();

    expect((await axe(container)).violations).toEqual([]);
  });
});
