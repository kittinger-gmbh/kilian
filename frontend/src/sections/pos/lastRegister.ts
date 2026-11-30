/** The register the person used last on this browser (research R10). Browser storage is a convenience only. */
export const LAST_REGISTER_KEY = "kilian.pos.lastRegister";

/** The remembered register id, or null when nothing is stored or storage is blocked. */
export function readLastRegister(): string | null {
  try {
    return window.localStorage.getItem(LAST_REGISTER_KEY);
  } catch {
    return null;
  }
}

/** Remembers the register id; a blocked storage is ignored. */
export function writeLastRegister(id: string): void {
  try {
    window.localStorage.setItem(LAST_REGISTER_KEY, id);
  } catch {
    // Private windows and blocked storage: the preselection simply does not persist.
  }
}
