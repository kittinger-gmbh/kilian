// The entries of a print dialog are kept while the User looks at the printer ("Druckerstatus", ui-routes.md "Print dialogs
// (changed)"): one slot in session storage, valid for 10 minutes. The page that opened the dialog restores it when the User
// returns; every access is wrapped, so a browser without session storage simply restores nothing.

export interface PrintDialogEntry {
  /** `article`: the quantity dialog of one article; `bulk`: "Alle Etiketten drucken" of one page. */
  kind: "article" | "bulk";
  /** The article id for `article`, the page path for `bulk`. */
  target: string;
  /** The count as the User typed it (quantity dialog only). */
  value?: string;
  /** The count of each line as the User typed it (bulk dialog only), by line id. */
  values?: Record<string, string>;
  /** The printer the User chose. */
  printerId?: string;
}

interface StoredEntry {
  at: number;
  entry: PrintDialogEntry;
}

const KEY = "kilian.printDialog.restore";
/** The time a kept entry stays valid. */
export const RESTORE_MS = 10 * 60 * 1000;

function read(): StoredEntry | null {
  try {
    const raw = window.sessionStorage.getItem(KEY);
    if (!raw) return null;
    const stored = JSON.parse(raw) as StoredEntry;
    return typeof stored.at === "number" && stored.entry ? stored : null;
  } catch {
    return null;
  }
}

function clear() {
  try {
    window.sessionStorage.removeItem(KEY);
  } catch {
    // Without session storage nothing is kept.
  }
}

/** Keeps the entry of the open dialog for the printer page the User is about to visit. */
export function rememberPrintDialog(entry: PrintDialogEntry, now = Date.now()): void {
  try {
    window.sessionStorage.setItem(KEY, JSON.stringify({ at: now, entry } satisfies StoredEntry));
  } catch {
    // Without session storage the dialog starts empty on return.
  }
}

/** The fresh entry of any dialog of this kind, without changing storage (a list page that opens the one it was left for). */
export function readAnyPrintDialog(
  kind: PrintDialogEntry["kind"],
  now = Date.now(),
): PrintDialogEntry | null {
  const stored = read();
  if (!stored || now - stored.at > RESTORE_MS) return null;
  return stored.entry.kind === kind ? stored.entry : null;
}

/**
 * The fresh entry of this dialog, without changing storage: the page reads it while it opens the dialog. Used by a
 * component that restores on mount (`consumePrintDialog` removes it once the dialog has taken it).
 */
export function readPrintDialog(
  kind: PrintDialogEntry["kind"],
  target: string,
  now = Date.now(),
): PrintDialogEntry | null {
  const entry = readAnyPrintDialog(kind, now);
  return entry !== null && entry.target === target ? entry : null;
}

/** Drops the kept entry once it was restored or when the dialog is closed or printed. */
export function consumePrintDialog(): void {
  clear();
}
