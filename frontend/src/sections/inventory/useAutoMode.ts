import { useEffect, useState } from "react";

/** Per device: the mode is a habit of the counting device, not of the user account. */
const STORAGE_KEY = "kilian.inventory.autoMode";

function readStored(): boolean {
  try {
    return window.localStorage.getItem(STORAGE_KEY) === "true";
  } catch {
    return false;
  }
}

function writeStored(value: boolean) {
  try {
    window.localStorage.setItem(STORAGE_KEY, String(value));
  } catch {
    // Storage is blocked or full: the mode still works for this visit.
  }
}

/**
 * The Automatikmodus of the capture page. Stored per device; Alt+A toggles it while the component
 * using the hook is mounted. Storage errors are swallowed.
 */
export function useAutoMode(): [boolean, (value: boolean) => void] {
  const [enabled, setEnabled] = useState(readStored);

  useEffect(() => {
    writeStored(enabled);
  }, [enabled]);

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (
        event.altKey &&
        !event.ctrlKey &&
        !event.metaKey &&
        !event.shiftKey &&
        event.code === "KeyA"
      ) {
        event.preventDefault();
        setEnabled((previous) => !previous);
      }
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, []);

  return [enabled, setEnabled];
}
