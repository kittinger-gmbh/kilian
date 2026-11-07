// Red until T035 (research R10). API the implementation (frontend/src/sections/inventory/useStickyFocus.ts) must provide:
//
//   export function useStickyFocus(ref: RefObject<HTMLElement | null>): { restoreFocus(): void };
//
// restoreFocus() focuses ref.current; the page calls it after a dialog closes and after a save or delete.
// Without a call, a focusout whose new target is null or not interactive (a click on empty space or on text) puts
// focus back on ref.current, while a focusout to an interactive element (button, link, checkbox, input, select,
// textarea, element with a tabindex) leaves focus where the user moved it (Tab to the checkbox, a table button, a
// link). While a [role="dialog"] is open the hook does not take focus back at all.

import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { useEffect, useRef } from "react";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { useStickyFocus } from "../../../src/sections/inventory/useStickyFocus";

// Kept after every render so a test can call restoreFocus like the page does after a dialog or a save.
let restoreFocus: () => void = () => {};

function Harness({ dialog = false }: { dialog?: boolean }) {
  const field = useRef<HTMLInputElement>(null);
  const sticky = useStickyFocus(field);
  useEffect(() => {
    restoreFocus = sticky.restoreFocus;
  });
  return (
    <div>
      <input ref={field} aria-label="EAN scannen oder eingeben" />
      <input type="checkbox" aria-label="Automatikmodus" />
      <button type="button">Eintrag bearbeiten</button>
      <a href="#erfasste-artikel">Artikel</a>
      <p>Erfasste Artikel</p>
      {dialog && (
        <div role="dialog" aria-label="Anzahl">
          <button type="button">Speichern</button>
        </div>
      )}
    </div>
  );
}

const field = () => screen.getByRole("textbox", { name: "EAN scannen oder eingeben" });
const checkbox = () => screen.getByRole("checkbox", { name: "Automatikmodus" });
const editButton = () => screen.getByRole("button", { name: "Eintrag bearbeiten" });
const link = () => screen.getByRole("link", { name: "Artikel" });
const dialogButton = () => screen.getByRole("button", { name: "Speichern" });

/** Gives the browser time to move focus after a focusout, for the cases where focus must stay put. */
const settle = () => new Promise((resolve) => setTimeout(resolve, 50));

describe("useStickyFocus", () => {
  it("restoreFocus returns focus to the field after a dialog closes, a save or a delete", () => {
    render(<Harness />);
    act(() => editButton().focus());
    expect(document.activeElement).toBe(editButton());

    act(() => restoreFocus());

    expect(document.activeElement).toBe(field());
  });

  it("takes focus back when the user clicks empty space (focusout to no element)", async () => {
    render(<Harness />);
    act(() => field().focus());

    act(() => field().blur());

    await waitFor(() => expect(document.activeElement).toBe(field()));
  });

  it("keeps focus on the checkbox when Tab moves to it", async () => {
    render(<Harness />);
    act(() => field().focus());

    act(() => checkbox().focus());
    await settle();

    expect(document.activeElement).toBe(checkbox());
  });

  it("keeps focus on a table button when the user moves to it", async () => {
    render(<Harness />);
    act(() => field().focus());

    act(() => editButton().focus());
    await settle();

    expect(document.activeElement).toBe(editButton());
  });

  it("keeps focus on a link when the user moves to it", async () => {
    render(<Harness />);
    act(() => field().focus());

    act(() => link().focus());
    await settle();

    expect(document.activeElement).toBe(link());
  });

  it("does not take focus while a dialog is open, even when focus leaves to no element", async () => {
    render(<Harness dialog />);
    act(() => dialogButton().focus());
    expect(document.activeElement).toBe(dialogButton());

    act(() => dialogButton().blur());
    await settle();

    expect(document.activeElement).not.toBe(field());
  });

  it("ignores a focusout event reported to an interactive element by its relatedTarget", async () => {
    render(<Harness />);
    act(() => field().focus());

    fireEvent.focusOut(field(), { relatedTarget: editButton() });
    act(() => editButton().focus());
    await settle();

    expect(document.activeElement).toBe(editButton());
  });

  it("the harness markup has no accessibility violations", async () => {
    // A page has a landmark around its content; the bare harness has none, which axe reports as "region".
    render(
      <main>
        <Harness />
      </main>,
    );

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
