import { useCallback, useEffect, type RefObject } from "react";

const INTERACTIVE =
  'button, a[href], input, select, textarea, summary, [tabindex], [contenteditable="true"]';

function isInteractive(target: EventTarget | null): boolean {
  return target instanceof Element && target.closest(INTERACTIVE) !== null;
}

/**
 * Keeps the keyboard focus on the scanner field (research R10). `restoreFocus` focuses it (after a dialog closes, a save
 * or a delete). When focus leaves to nothing or to a non-interactive element (a click on empty space or on text) it comes
 * back; a move to a button, link or form control (Tab, a click on it) is respected, and so is any open dialog.
 */
export function useStickyFocus(ref: RefObject<HTMLElement | null>): { restoreFocus(): void } {
  const restoreFocus = useCallback(() => {
    ref.current?.focus();
  }, [ref]);

  useEffect(() => {
    let timer: number | undefined;
    const onFocusOut = (event: FocusEvent) => {
      if (isInteractive(event.relatedTarget)) {
        return;
      }
      window.clearTimeout(timer);
      // The new focus target is only known once the browser has moved focus.
      timer = window.setTimeout(() => {
        const field = ref.current;
        if (!field || document.activeElement === field) {
          return;
        }
        if (isInteractive(document.activeElement)) {
          return;
        }
        if (document.querySelector('[role="dialog"], dialog[open]')) {
          return;
        }
        field.focus();
      }, 0);
    };
    document.addEventListener("focusout", onFocusOut);
    return () => {
      document.removeEventListener("focusout", onFocusOut);
      window.clearTimeout(timer);
    };
  }, [ref]);

  return { restoreFocus };
}
