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
//   - label "Artikel suchen (EAN, Herstellerartikelnummer oder Name)", button "Suchen"; Enter starts the lookup and
//     never submits the surrounding form.
//   - an EAN hit adds the article (`onAdd`) and clears the field; text hits open the preview dialog.
//   - no hit: delivery → for an EAN the EAN dialog (search by name or manufacturer number with `mode=text`, create with
//     the EAN, cancel); for text the two create buttons (`onCreate` with the name or the manufacturer number);
//     transfer/correction → inline "Kein Artikel gefunden.".
//   - an EAN of another vendor's article → inline error naming the article (link, new tab), no prompt.
//   - an EAN with a wrong check digit (`invalidEan`) → inline "{input} ist keine gültige EAN.", no prompt, text kept.
//   - an article number of another vendor (text result with `otherVendor`) → inline error with link, no preview, no prompt.

// Camera (feature 006, US7; contracts/ui-routes.md "Camera scanner", research R17): the field renders
// CameraScanButton in mode "once". The camera module is replaced by this stub with the same props: "Mit Kamera
// scannen" opens a dialog "Kamera-Scanner" whose "Code 4006381333931 erkennen" delivers the code (onCode) and closes
// it (onClose("code")). The real dialog is covered by tests/unit/camera.
vi.mock("../../../src/components/camera/CameraScanButton", async () => {
  const { useState } = await import("react");
  return {
    CameraScanButton: function CameraScanButtonStub(props: {
      mode: "once" | "continuous" | "session";
      onCode: (digits: string) => void;
      onClose?: (reason?: "code" | "user") => void;
    }) {
      const [open, setOpen] = useState(false);
      if (!open) {
        return (
          <button type="button" onClick={() => setOpen(true)}>
            Mit Kamera scannen
          </button>
        );
      }
      return (
        <div role="dialog" aria-label="Kamera-Scanner" data-mode={props.mode}>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              props.onCode("4006381333931");
              props.onClose?.("code");
            }}
          >
            Code 4006381333931 erkennen
          </button>
        </div>
      );
    },
  };
});

beforeEach(() => setViewport(false));

function renderField(
  overrides: Partial<{
    onLookup: (input: string) => Promise<ArticleLookupResult>;
    onAdd: (article: LookupArticle) => void;
    onCreate: (
      prefill: { ean: string } | { name: string } | { manufacturerNumber: string },
    ) => void;
    onReactivate: (article: LookupArticle) => Promise<boolean>;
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

  it("fewer than 3 characters of text say so without a request", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input } = renderField({ onLookup });

    await userEvent.type(input, "  Ke {Enter}");

    expect((await screen.findByRole("alert")).textContent).toBe(t("stock.lookup.tooShort"));
    expect(onLookup).not.toHaveBeenCalled();
    expect((input as HTMLInputElement).value).toBe("  Ke ");
  });

  it("an EAN is not held to the minimum length", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "ean",
      match: CANDLE,
    }));
    const { input } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    await waitFor(() => expect(onLookup).toHaveBeenCalledWith(CANDLE_EAN));
  });

  describe("a deactivated article", () => {
    const eanOfPaper = async (): Promise<ArticleLookupResult> => ({ kind: "ean", match: PAPER });

    it("an EAN hit asks to reactivate it; confirming reactivates, then adds it as active", async () => {
      const onReactivate = vi.fn(async () => true);
      const { input, props } = renderField({ onLookup: eanOfPaper, onReactivate });

      await userEvent.type(input, `${CANDLE_EAN}{Enter}`);
      const dialog = await screen.findByRole("alertdialog", {
        name: t("stock.inactivePrompt.title"),
      });
      expect(
        within(dialog).getByText(t("stock.inactivePrompt.body", { name: PAPER.name })),
      ).toBeTruthy();
      expect(props.onAdd).not.toHaveBeenCalled();
      await userEvent.click(
        within(dialog).getByRole("button", { name: t("stock.inactivePrompt.confirm") }),
      );

      await waitFor(() => expect(props.onAdd).toHaveBeenCalledWith({ ...PAPER, isActive: true }));
      expect(onReactivate).toHaveBeenCalledWith(PAPER);
      expect((input as HTMLInputElement).value).toBe("");
    });

    it("choosing it in the preview asks the same", async () => {
      const onReactivate = vi.fn(async () => true);
      const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
        kind: "text",
        matches: [CANDLE, PAPER],
        matchCount: 2,
      }));
      const { input, props } = renderField({ onLookup, onReactivate });

      await userEvent.type(input, "Kerze{Enter}");
      await userEvent.click(await screen.findByRole("row", { name: /Kerzenstummel weiß/ }));
      await screen.findByRole("alertdialog", { name: t("stock.inactivePrompt.title") });
      await userEvent.click(
        screen.getByRole("button", { name: t("stock.inactivePrompt.confirm") }),
      );

      await waitFor(() => expect(props.onAdd).toHaveBeenCalledWith({ ...PAPER, isActive: true }));
    });

    it("Cancel adds nothing and keeps the text", async () => {
      const onReactivate = vi.fn(async () => true);
      const { input, props } = renderField({ onLookup: eanOfPaper, onReactivate });

      await userEvent.type(input, `${CANDLE_EAN}{Enter}`);
      await screen.findByRole("alertdialog");
      await userEvent.click(screen.getByRole("button", { name: "Abbrechen" }));

      expect(onReactivate).not.toHaveBeenCalled();
      expect(props.onAdd).not.toHaveBeenCalled();
      expect((input as HTMLInputElement).value).toBe(CANDLE_EAN);
    });

    it("a failed reactivation adds nothing and keeps the dialog", async () => {
      const onReactivate = vi.fn(async () => false);
      const { input, props } = renderField({ onLookup: eanOfPaper, onReactivate });

      await userEvent.type(input, `${CANDLE_EAN}{Enter}`);
      await userEvent.click(
        await screen.findByRole("button", { name: t("stock.inactivePrompt.confirm") }),
      );

      await waitFor(() => expect(onReactivate).toHaveBeenCalled());
      expect(props.onAdd).not.toHaveBeenCalled();
      expect(screen.getByRole("alertdialog")).toBeTruthy();
    });

    it("without the permission to reactivate it only says it cannot be recorded", async () => {
      const { input, props } = renderField({ onLookup: eanOfPaper });

      await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

      expect((await screen.findByRole("alert")).textContent).toBe(
        t("stock.lookup.inactive", { name: PAPER.name }),
      );
      expect(screen.queryByRole("alertdialog")).toBeNull();
      expect(props.onAdd).not.toHaveBeenCalled();
    });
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

  it("a delivery without a hit for an EAN opens the EAN dialog, which creates with the EAN", async () => {
    const onLookup = vi.fn(async () => noHit);
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.eanMiss.create") }));
    expect(props.onCreate).toHaveBeenCalledWith({ ean: CANDLE_EAN });
  });

  it("the EAN dialog's search re-runs the lookup as text with the same input, and its result follows the text rules", async () => {
    const onLookup = vi.fn(async (input: string, mode?: "text"): Promise<ArticleLookupResult> =>
      mode === "text" ? { kind: "text", matches: [CANDLE], matchCount: 1 } : noHit,
    );
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);
    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.eanMiss.search") }));

    await waitFor(() => expect(onLookup).toHaveBeenLastCalledWith(CANDLE_EAN, "text"));
    expect(
      await screen.findByRole("dialog", { name: t("stock.preview.title", { input: CANDLE_EAN }) }),
    ).toBeTruthy();
    expect(props.onAdd).not.toHaveBeenCalled();
    expect(props.onCreate).not.toHaveBeenCalled();
  });

  it("the EAN dialog's search without a text hit offers the text create buttons", async () => {
    const onLookup = vi.fn(async (_input: string, mode?: "text"): Promise<ArticleLookupResult> =>
      mode === "text" ? emptyText : noHit,
    );
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);
    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("stock.eanMiss.search") }));

    await waitFor(() => expect(onLookup).toHaveBeenLastCalledWith(CANDLE_EAN, "text"));
    await userEvent.click(
      await screen.findByRole("button", {
        name: `Neuer Artikel mit Herstellerartikelnummer „${CANDLE_EAN}“`,
      }),
    );
    expect(props.onCreate).toHaveBeenCalledWith({ manufacturerNumber: CANDLE_EAN });
  });

  it("the EAN dialog's Cancel keeps the input", async () => {
    const onLookup = vi.fn(async () => noHit);
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);
    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(within(dialog).getByRole("button", { name: t("common.cancel") }));

    expect(props.onCreate).not.toHaveBeenCalled();
    expect((input as HTMLInputElement).value).toBe(CANDLE_EAN);
  });

  it("a delivery without a text hit offers the two create buttons, the name and the manufacturer number", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, "Kerze{Enter}");

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Neuer Artikel mit Name „Kerze“" }),
    );
    expect(props.onCreate).toHaveBeenLastCalledWith({ name: "Kerze" });

    await userEvent.clear(input);
    await userEvent.type(input, "Kerze{Enter}");
    const again = await screen.findByRole("alertdialog", { name: t("stock.create.title") });
    await userEvent.click(
      within(again).getByRole("button", {
        name: "Neuer Artikel mit Herstellerartikelnummer „Kerze“",
      }),
    );
    expect(props.onCreate).toHaveBeenLastCalledWith({ manufacturerNumber: "Kerze" });
  });

  it("without a create option (transfer, correction) a miss is shown inline", async () => {
    const onLookup = vi.fn(async () => emptyText);
    const { input } = renderField({ onLookup, onCreate: undefined });

    await userEvent.type(input, "Kerze{Enter}");

    expect(await screen.findByText(t("stock.lookup.none"))).toBeTruthy();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("without a create option an EAN miss is shown inline, not as a dialog", async () => {
    const onLookup = vi.fn(async () => noHit);
    const { input } = renderField({ onLookup, onCreate: undefined });

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    expect(await screen.findByText(t("stock.lookup.none"))).toBeTruthy();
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

  it("an EAN with a wrong check digit is an inline error: no create prompt, the text stays", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({ kind: "invalidEan" }));
    const invalid = "4006381333932";
    const { input, props } = renderField({ onLookup });

    await userEvent.type(input, `${invalid}{Enter}`);

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toBe(t("stock.lookup.invalidEan", { input: invalid }));
    expect(alert.textContent).toBe(`${invalid} ist keine gültige EAN.`);
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(props.onCreate).not.toHaveBeenCalled();
    expect(props.onAdd).not.toHaveBeenCalled();
    expect((input as HTMLInputElement).value).toBe(invalid);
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

  describe("camera", () => {
    it("opens the camera in mode once next to the field", async () => {
      renderField();

      await userEvent.click(screen.getByRole("button", { name: "Mit Kamera scannen" }));

      expect(screen.getByRole("dialog", { name: "Kamera-Scanner" }).getAttribute("data-mode")).toBe(
        "once",
      );
    });

    it("a camera code runs the same handler as typing and Enter, and the camera closes", async () => {
      const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
        kind: "ean",
        match: CANDLE,
      }));
      const { input, props } = renderField({ onLookup });

      await userEvent.click(screen.getByRole("button", { name: "Mit Kamera scannen" }));
      await userEvent.click(screen.getByRole("button", { name: `Code ${CANDLE_EAN} erkennen` }));

      await waitFor(() => expect(onLookup).toHaveBeenCalledWith(CANDLE_EAN));
      await waitFor(() => expect(props.onAdd).toHaveBeenCalledWith(CANDLE));
      expect((input as HTMLInputElement).value).toBe("");
      expect(screen.queryByRole("dialog", { name: "Kamera-Scanner" })).toBeNull();
    });
  });
});
