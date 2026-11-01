import { act, render, renderHook, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useEffect, useRef } from "react";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { parseQuantity } from "../../../src/components/decimal";
import { t } from "../../../src/i18n/de";
import {
  useDecimalConfirm,
  type DecimalConfirm,
} from "../../../src/sections/stock/useDecimalConfirm";
import { setViewport } from "../shellTestUtils";

// Contract (research R9, ui-routes.md "Dialogs" → "Decimal confirmation"): a count with decimals asks on leaving the
// field: "Kommazahl bestätigen" / "Soll für „{article}“ die Menge {value} übernommen werden?" / "Übernehmen" (accept,
// the value is released) / "Korrigieren" (back to the field, value selected). A confirmed value is not asked again
// until it changes; values loaded from the server count as confirmed; unconfirmed values are not "confirmed" for
// the autosave document.

beforeEach(() => setViewport(false));

const ARTICLE = "Stumpenkerze rot";
const KEY = "line-1:shelf";

/** A count field that asks on blur, as the editor's count cells do. */
function Harness({
  preConfirmed,
  onAccept,
  onHook,
}: {
  preConfirmed?: number;
  onAccept: (value: number) => void;
  onHook?: (hook: DecimalConfirm) => void;
}) {
  const hook = useDecimalConfirm();
  const field = useRef<HTMLInputElement>(null);
  useEffect(() => {
    if (preConfirmed !== undefined) hook.markConfirmed(KEY, preConfirmed);
    // Only on mount: values loaded from the server are confirmed once.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  useEffect(() => {
    onHook?.(hook);
  });
  return (
    <>
      <label htmlFor="count">{`Menge ${ARTICLE}`}</label>
      <input
        id="count"
        ref={field}
        inputMode="decimal"
        onBlur={(event) => {
          const value = parseQuantity(event.target.value);
          if (value === null) return;
          hook.confirm({
            key: KEY,
            articleName: ARTICLE,
            value,
            accept: () => onAccept(value),
            correct: () => {
              field.current?.focus();
              field.current?.select();
            },
          });
        }}
      />
      {hook.dialog}
    </>
  );
}

describe("useDecimalConfirm", () => {
  it("asks on leaving a count with decimals, naming the article and the value", async () => {
    render(<Harness onAccept={vi.fn()} />);

    await userEvent.type(screen.getByLabelText(`Menge ${ARTICLE}`), "2,5");
    await userEvent.tab();

    const dialog = await screen.findByRole("alertdialog", { name: t("stock.decimal.title") });
    expect(dialog.textContent ?? "").toContain(
      t("stock.decimal.body", { article: ARTICLE, value: "2,5" }),
    );
  });

  it("Übernehmen releases the value and closes the dialog", async () => {
    const onAccept = vi.fn();
    render(<Harness onAccept={onAccept} />);

    await userEvent.type(screen.getByLabelText(`Menge ${ARTICLE}`), "2,5");
    await userEvent.tab();
    await userEvent.click(await screen.findByRole("button", { name: t("stock.decimal.accept") }));

    expect(onAccept).toHaveBeenCalledWith(2.5);
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
  });

  it("Korrigieren returns to the field with the value selected and releases nothing", async () => {
    const onAccept = vi.fn();
    render(<Harness onAccept={onAccept} />);
    const field = screen.getByLabelText(`Menge ${ARTICLE}`) as HTMLInputElement;

    await userEvent.type(field, "2,5");
    await userEvent.tab();
    await userEvent.click(await screen.findByRole("button", { name: t("stock.decimal.correct") }));

    await waitFor(() => expect(document.activeElement).toBe(field));
    expect(field.selectionStart).toBe(0);
    expect(field.selectionEnd).toBe("2,5".length);
    expect(onAccept).not.toHaveBeenCalled();
  });

  it("a confirmed value is not asked again until it changes", async () => {
    const onAccept = vi.fn();
    render(<Harness onAccept={onAccept} />);
    const field = screen.getByLabelText(`Menge ${ARTICLE}`);

    await userEvent.type(field, "2,5");
    await userEvent.tab();
    await userEvent.click(await screen.findByRole("button", { name: t("stock.decimal.accept") }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());

    await userEvent.click(field);
    await userEvent.tab();

    expect(onAccept).toHaveBeenCalledTimes(2);
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("a changed value is asked again", async () => {
    const onAccept = vi.fn();
    render(<Harness onAccept={onAccept} />);
    const field = screen.getByLabelText(`Menge ${ARTICLE}`);

    await userEvent.type(field, "2,5");
    await userEvent.tab();
    await userEvent.click(await screen.findByRole("button", { name: t("stock.decimal.accept") }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());

    await userEvent.click(field);
    await userEvent.clear(field);
    await userEvent.type(field, "2,75");
    await userEvent.tab();

    expect(
      (await screen.findByRole("alertdialog", { name: t("stock.decimal.title") })).textContent ??
        "",
    ).toContain("2,75");
  });

  it("whole numbers are never asked", async () => {
    const onAccept = vi.fn();
    render(<Harness onAccept={onAccept} />);

    await userEvent.type(screen.getByLabelText(`Menge ${ARTICLE}`), "3");
    await userEvent.tab();

    expect(onAccept).toHaveBeenCalledWith(3);
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("a value loaded from the server counts as confirmed", async () => {
    const onAccept = vi.fn();
    render(<Harness preConfirmed={2.5} onAccept={onAccept} />);

    await userEvent.type(screen.getByLabelText(`Menge ${ARTICLE}`), "2,5");
    await userEvent.tab();

    expect(onAccept).toHaveBeenCalledWith(2.5);
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("only confirmed values are reported as confirmed", async () => {
    let hook: DecimalConfirm | undefined;
    render(<Harness onAccept={vi.fn()} onHook={(h) => (hook = h)} />);

    expect(hook!.isConfirmed(KEY, 2.5)).toBe(false);
    expect(hook!.isConfirmed(KEY, 3)).toBe(true);

    await userEvent.type(screen.getByLabelText(`Menge ${ARTICLE}`), "2,5");
    await userEvent.tab();
    await userEvent.click(await screen.findByRole("button", { name: t("stock.decimal.accept") }));

    await waitFor(() => expect(hook!.isConfirmed(KEY, 2.5)).toBe(true));
    expect(hook!.isConfirmed(KEY, 2.75)).toBe(false);
  });

  it("the hook can be used without a rendered field", () => {
    const { result } = renderHook(() => useDecimalConfirm());

    act(() => result.current.markConfirmed("x", 0.5));

    expect(result.current.isConfirmed("x", 0.5)).toBe(true);
  });

  it("the open dialog has no accessibility violations", async () => {
    const { container } = render(<Harness onAccept={vi.fn()} />);
    await userEvent.type(screen.getByLabelText(`Menge ${ARTICLE}`), "2,5");
    await userEvent.tab();
    await screen.findByRole("alertdialog");

    expect((await axe(container)).violations).toEqual([]);
    expect(
      within(screen.getByRole("alertdialog")).getByRole("button", {
        name: t("stock.decimal.accept"),
      }),
    ).toBeTruthy();
  });
});
