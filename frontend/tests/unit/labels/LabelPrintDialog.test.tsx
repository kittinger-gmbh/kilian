import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { LabelPrintDialog } from "../../../src/sections/labels/LabelPrintDialog";
import { setViewport } from "../shellTestUtils";
import { json } from "../detailsTestUtils";
import { AuthWrapper, KASSE, KELLER, LAGER } from "./labelTestUtils";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Quantity dialog (LabelPrintDialog)"):
//   - native <dialog>, title "Etiketten drucken"; the article is read on open ("Wird geladen …", "Drucken" disabled);
//   - body: name (bold), "Haupt-EAN: 4 006381 333931", "Preis auf dem Etikett: € 9,90";
//   - no EAN → "Für Etiketten wird eine EAN benötigt." and "Drucken" disabled;
//   - field "Anzahl Etiketten" (text, numeric), focused and selected, prefilled with the prop;
//   - validation on confirm: "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.", or the limit message;
//   - Enter confirms, Esc cancels and focus returns to the opener; "Wird gedruckt …" ignores repeats;
//   - outcomes: sent closes (onPrinted); failed / unknown / noEan / network stay open with role="alert".
// Feature 011 (contracts/ui-routes.md, "Print dialogs (changed)"): first field "Drucker" (pre-selected default when available,
// else "Bitte einen Drucker wählen." on submit), the request carries `printerId`, onPrinted also reports `printerName`,
// refusals name the printer, `printerNotFound` reloads the field.
// Props used here: articleId, prefill, hint?, limitMessage?, onClose, onPrinted({ labelCount, articleName }).

const ID = "0195f6a0-0000-7000-8000-000000000001";
const NAME = "Stumpenkerze rot";
const EAN = "4006381333931";
const RANGE_ERROR = "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.";
const LIMIT =
  "Pro Druck sind höchstens 50 Etiketten möglich. Bitte drucken Sie in mehreren Teilen.";

const fetchMock = vi.fn();

const article = (
  eans: { ean: string; isCustom: boolean; isMain: boolean }[] = [
    { ean: EAN, isCustom: false, isMain: true },
  ],
) => ({
  id: ID,
  name: NAME,
  manufacturerNumber: "HK-1042",
  sellingPrice: 9.9,
  buyingPrice: 3.98,
  isActive: true,
  eans,
  etag: '"1"',
});

type Respond = () => Promise<Response>;
interface Serve {
  article?: Respond;
  print?: (init: RequestInit) => Promise<Response>;
  printers?: unknown[];
}

/** Fake server: the article read and the print request. Unset handlers answer with a sent print. */
function serve({ article: readArticle, print, printers = [KELLER, KASSE, LAGER] }: Serve = {}) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/printers") return Promise.resolve(json(200, printers));
    if (url === `/api/articles/${ID}`)
      return readArticle ? readArticle() : Promise.resolve(json(200, article(), { ETag: '"1"' }));
    if (url === "/api/label-prints")
      return print
        ? print(init ?? {})
        : Promise.resolve(json(200, { outcome: "sent", articleCount: 1, labelCount: 1 }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const printBodies = () =>
  fetchMock.mock.calls
    .filter(([url]) => url === "/api/label-prints")
    .map(([, init]) => JSON.parse((init as RequestInit).body as string));

interface Props {
  articleId?: string;
  prefill?: number;
  hint?: string;
  limitMessage?: string;
}

/** Opens the dialog from a button, as the page does; closing returns focus to that button. */
function renderDialog(props: Props = {}) {
  const onClose = vi.fn();
  const onPrinted = vi.fn();
  function Host() {
    const [open, setOpen] = useState(false);
    return (
      <>
        <button type="button" onClick={() => setOpen(true)}>
          Öffnen
        </button>
        {open && (
          <LabelPrintDialog
            articleId={props.articleId ?? ID}
            prefill={props.prefill ?? 1}
            hint={props.hint}
            limitMessage={props.limitMessage}
            onClose={() => {
              onClose();
              setOpen(false);
            }}
            onPrinted={(result: unknown) => {
              onPrinted(result);
              setOpen(false);
            }}
          />
        )}
      </>
    );
  }
  const view = render(<Host />, { wrapper: AuthWrapper });
  return { ...view, onClose, onPrinted, opener: screen.getByRole("button", { name: "Öffnen" }) };
}

async function openDialog(props: Props = {}) {
  const handlers = renderDialog(props);
  await userEvent.click(handlers.opener);
  const dialog = screen.getByRole("dialog", { name: "Etiketten drucken" });
  return {
    ...handlers,
    dialog,
    field: () => screen.getByRole("textbox", { name: "Anzahl Etiketten" }) as HTMLInputElement,
  };
}

async function loadedDialog(props: Props = {}, selects = true) {
  const opened = await openDialog(props);
  await screen.findByText(NAME);
  if (selects) await waitFor(() => expect(printerField().textContent).toContain("Kasse"));
  return opened;
}

const printerField = () => screen.getByRole("combobox", { name: /Drucker/ });

describe("LabelPrintDialog", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockReset();
    serve();
  });

  it("reads the article on open: 'Wird geladen …' and a disabled 'Drucken' until it arrives", async () => {
    serve({ article: () => new Promise<Response>(() => {}) });
    const { dialog } = await openDialog();

    expect(within(dialog).getByText("Wird geladen …")).toBeTruthy();
    expect(
      (within(dialog).getByRole("button", { name: "Drucken" }) as HTMLButtonElement).disabled,
    ).toBe(true);
    expect(fetchMock).toHaveBeenCalledWith(`/api/articles/${ID}`, expect.anything());
  });

  it("shows the name in bold, the main EAN grouped and the label price", async () => {
    const { dialog } = await loadedDialog();

    expect(within(dialog).getByText(NAME).closest("strong, b")).not.toBeNull();
    expect(within(dialog).getByText("Haupt-EAN: 4 006381 333931")).toBeTruthy();
    expect(within(dialog).getByText("Preis auf dem Etikett: € 9,90")).toBeTruthy();
    expect(
      (within(dialog).getByRole("button", { name: "Drucken" }) as HTMLButtonElement).disabled,
    ).toBe(false);
  });

  it("without an EAN says so and keeps 'Drucken' disabled", async () => {
    serve({ article: () => Promise.resolve(json(200, article([]), { ETag: '"1"' })) });
    const { dialog } = await loadedDialog();

    expect(within(dialog).getByText("Für Etiketten wird eine EAN benötigt.")).toBeTruthy();
    expect(
      (within(dialog).getByRole("button", { name: "Drucken" }) as HTMLButtonElement).disabled,
    ).toBe(true);
  });

  it("without a stored price says the label is printed without one and shows no price line (FR-020)", async () => {
    serve({
      article: () =>
        Promise.resolve(json(200, { ...article(), sellingPrice: null }, { ETag: '"1"' })),
    });
    const { dialog } = await loadedDialog();

    expect(within(dialog).getByText("Das Etikett wird ohne Preis gedruckt.")).toBeTruthy();
    expect(within(dialog).queryByText(/Preis auf dem Etikett/)).toBeNull();
    expect(
      (within(dialog).getByRole("button", { name: "Drucken" }) as HTMLButtonElement).disabled,
    ).toBe(false);
  });

  it("focuses and selects the count field, prefilled with 1 or the prop value", async () => {
    const { field } = await loadedDialog();

    const input = field();
    expect(input.getAttribute("type")).toBe("text");
    expect(input.getAttribute("inputmode")).toBe("numeric");
    expect(input.value).toBe("1");
    expect(document.activeElement).toBe(input);
    expect(input.selectionStart).toBe(0);
    expect(input.selectionEnd).toBe(1);
  });

  it("prefills the count from the prop", async () => {
    const { field } = await loadedDialog({ prefill: 5 });

    expect(field().value).toBe("5");
  });

  it("shows the rounded-up hint for a delivery total", async () => {
    const { dialog } = await loadedDialog({
      prefill: 8,
      hint: "Die Liefermenge 7 wurde auf 8 aufgerundet.",
    });

    expect(within(dialog).getByText("Die Liefermenge 7 wurde auf 8 aufgerundet.")).toBeTruthy();
  });

  it.each(["", "0", "-1", "2,5", "51"])(
    "refuses %j at the field and stays open without printing",
    async (value) => {
      const { dialog, field } = await loadedDialog();

      await userEvent.clear(field());
      if (value !== "") await userEvent.type(field(), value);
      await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

      expect(within(dialog).getByText(RANGE_ERROR)).toBeTruthy();
      expect(field().getAttribute("aria-invalid")).toBe("true");
      expect(screen.getByRole("dialog", { name: "Etiketten drucken" })).toBeTruthy();
      expect(printBodies()).toHaveLength(0);
    },
  );

  it("shows the limit message at once for a total above 50 and does not print", async () => {
    const { dialog, field } = await loadedDialog({ prefill: 60, limitMessage: LIMIT });

    expect(within(dialog).getByText(LIMIT)).toBeTruthy();
    expect(field().value).toBe("60");

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(within(dialog).getByText(LIMIT)).toBeTruthy();
    expect(screen.queryByText(RANGE_ERROR)).toBeNull();
    expect(printBodies()).toHaveLength(0);
  });

  it("Enter confirms with the typed count and a fresh jobId", async () => {
    const { onPrinted, onClose, field } = await loadedDialog();

    await userEvent.clear(field());
    await userEvent.type(field(), "3{Enter}");

    const [body] = printBodies();
    expect(body.jobId).toMatch(/^[0-9a-f-]{36}$/i);
    expect(body.items).toMatchObject([{ articleId: ID, count: 3 }]);
    expect(onPrinted).toHaveBeenCalledWith(expect.objectContaining({ labelCount: 3 }));
    expect(onClose).not.toHaveBeenCalled();
  });

  it("Escape cancels without printing and returns focus to the opener", async () => {
    const { onClose, opener } = await loadedDialog();

    await userEvent.keyboard("{Escape}");

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(printBodies()).toHaveLength(0);
    expect(document.activeElement).toBe(opener);
  });

  it("while printing shows 'Wird gedruckt …' and ignores a repeated Enter or click", async () => {
    serve({ print: () => new Promise<Response>(() => {}) });
    const { dialog, field, onPrinted } = await loadedDialog();

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));
    const busy = within(dialog).getByRole("button", { name: "Wird gedruckt …" });
    expect((busy as HTMLButtonElement).disabled).toBe(true);

    field().focus();
    await userEvent.keyboard("{Enter}");
    await userEvent.click(busy);

    expect(printBodies()).toHaveLength(1);
    expect(onPrinted).not.toHaveBeenCalled();
  });

  it("a failed print stays open with the count and the reason in role=alert", async () => {
    serve({
      print: () =>
        Promise.resolve(
          json(200, {
            outcome: "failed",
            reason: "printerOffline",
            articleCount: 1,
            labelCount: 3,
          }),
        ),
    });
    const { dialog, field, onPrinted } = await loadedDialog();

    await userEvent.clear(field());
    await userEvent.type(field(), "3{Enter}");

    const alert = await within(dialog).findByRole("alert");
    expect(alert.textContent).toBe(
      "Die Etiketten konnten nicht gedruckt werden: Der Etikettendrucker ist nicht erreichbar. Bitte prüfen Sie, ob der Druckdienst im Geschäft läuft.",
    );
    expect(field().value).toBe("3");
    expect(
      (within(dialog).getByRole("button", { name: "Drucken" }) as HTMLButtonElement).disabled,
    ).toBe(false);
    expect(onPrinted).not.toHaveBeenCalled();
  });

  it.each([
    [
      "unknown outcome",
      () => Promise.resolve(json(200, { outcome: "unknown", articleCount: 1, labelCount: 3 })),
      "Unklar, ob die Etiketten auf „Kasse“ gedruckt wurden. Bitte prüfen Sie den Drucker, bevor Sie erneut drucken.",
    ],
    [
      "409 noEan",
      () => Promise.resolve(json(409, { status: 409, code: "noEan", articleId: ID })),
      "Für Etiketten wird eine EAN benötigt.",
    ],
    [
      "409 priceTooHigh",
      () => Promise.resolve(json(409, { status: 409, code: "priceTooHigh", articleId: ID })),
      "Der Verkaufspreis ist zu hoch für das Etikett (höchstens € 9.999,99).",
    ],
    [
      "5xx",
      () => Promise.resolve(json(500, { status: 500, title: "Fehler" })),
      "Die Etiketten konnten nicht gedruckt werden. Bitte versuchen Sie es erneut.",
    ],
    [
      "network error",
      () => Promise.reject(new TypeError("Failed to fetch")),
      "Die Etiketten konnten nicht gedruckt werden. Bitte versuchen Sie es erneut.",
    ],
  ])("stays open with role=alert for %s", async (_name, respond, text) => {
    serve({ print: respond });
    const { dialog, field, onPrinted } = await loadedDialog();

    await userEvent.clear(field());
    await userEvent.type(field(), "3{Enter}");

    expect((await within(dialog).findByRole("alert")).textContent).toContain(text);
    expect(screen.getByRole("dialog", { name: "Etiketten drucken" })).toBeTruthy();
    expect(onPrinted).not.toHaveBeenCalled();
  });

  it("shows 'Drucker' as the first field with the default printer pre-selected", async () => {
    const { dialog, field } = await loadedDialog();

    const form = dialog.querySelector("form") as HTMLFormElement;
    const controls = Array.from(form.querySelectorAll("[role=combobox], input"));
    expect(controls[0]).toBe(printerField());
    expect(controls[1]).toBe(field());
    expect(printerField().textContent).toContain("Kasse");
  });

  it("lists the printers with the status when not ready and the unavailable one disabled", async () => {
    await loadedDialog();

    await userEvent.click(printerField());

    const options = screen.getAllByRole("option");
    expect(options.map((option) => option.textContent)).toEqual([
      "Keller – Ausgeschaltet",
      "Kasse",
      "Lager",
    ]);
    expect(options[0]?.getAttribute("aria-disabled")).toBe("true");
  });

  it("sends the printerId of the pre-selected printer and reports the printer name", async () => {
    const { onPrinted, field } = await loadedDialog();

    await userEvent.clear(field());
    await userEvent.type(field(), "3{Enter}");

    expect(printBodies()[0]).toMatchObject({
      printerId: KASSE.id,
      items: [{ articleId: ID, count: 3 }],
    });
    expect(onPrinted).toHaveBeenCalledWith({
      labelCount: 3,
      articleName: NAME,
      printerName: "Kasse",
    });
  });

  it("sends the printer the User chose", async () => {
    const { dialog } = await loadedDialog();

    await userEvent.click(printerField());
    await userEvent.click(screen.getByRole("option", { name: "Lager" }));
    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(printBodies()[0]).toMatchObject({ printerId: LAGER.id });
  });

  it("without a default pre-selects nothing and asks for a printer at the field on submit", async () => {
    serve({ printers: [{ ...KASSE, isDefault: false }, LAGER] });
    const { dialog } = await loadedDialog({}, false);
    await waitFor(() => expect(printerField().textContent).toContain("Drucker wählen"));

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect(within(dialog).getByText("Bitte einen Drucker wählen.")).toBeTruthy();
    expect(printerField().getAttribute("aria-invalid")).toBe("true");
    expect(printBodies()).toHaveLength(0);

    await userEvent.click(printerField());
    await userEvent.click(screen.getByRole("option", { name: "Lager" }));
    expect(within(dialog).queryByText("Bitte einen Drucker wählen.")).toBeNull();
  });

  it("with an unavailable default pre-selects nothing", async () => {
    serve({ printers: [{ ...KASSE, status: "notConnected", available: false }, LAGER] });
    await loadedDialog({}, false);

    await waitFor(() => expect(printerField().textContent).toContain("Drucker wählen"));
  });

  it("keeps the printer the User chose when a poll changes the default", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const { dialog } = await loadedDialog();
      await userEvent.click(printerField());
      await userEvent.click(screen.getByRole("option", { name: "Lager" }));
      serve({ printers: [KELLER, { ...KASSE, isDefault: false }, { ...LAGER, isDefault: true }] });

      await act(async () => vi.advanceTimersByTimeAsync(15_000));

      expect(printerField().textContent).toContain("Lager");
      await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));
      expect(printBodies()[0]).toMatchObject({ printerId: LAGER.id });
    } finally {
      vi.useRealTimers();
    }
  });

  it.each([
    ["noLabels", "In „Kasse“ sind keine Etiketten."],
    ["paused", "„Kasse“ ist pausiert."],
    ["error", "„Kasse“ meldet einen Fehler."],
    ["notConnected", "„Kasse“ ist nicht verbunden."],
    ["switchedOff", "„Kasse“ ist ausgeschaltet."],
  ])("409 printerUnavailable with status %s names the printer", async (status, text) => {
    // The refusal carries the printer status in the body's `printerStatus` (the ProblemDetails `status` is the HTTP code).
    serve({
      print: () =>
        Promise.resolve(json(409, { code: "printerUnavailable", printerStatus: status })),
    });
    const { dialog } = await loadedDialog();

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect((await within(dialog).findByRole("alert")).textContent).toContain(text);
  });

  it("404 printerNotFound says the printer is gone and reloads the field", async () => {
    serve({ print: () => Promise.resolve(json(404, { status: 404, code: "printerNotFound" })) });
    const { dialog } = await loadedDialog();
    const loads = () => fetchMock.mock.calls.filter(([url]) => url === "/api/printers").length;
    const before = loads();

    await userEvent.click(within(dialog).getByRole("button", { name: "Drucken" }));

    expect((await within(dialog).findByRole("alert")).textContent).toContain(
      "„Kasse“ gibt es nicht mehr.",
    );
    await waitFor(() => expect(loads()).toBeGreaterThan(before));
  });

  it("has no accessibility violations", async () => {
    const { dialog } = await loadedDialog();

    expect((await axe(dialog)).violations).toEqual([]);
  });
});
