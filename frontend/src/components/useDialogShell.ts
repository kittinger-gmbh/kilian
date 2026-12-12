import { useEffect, useId, useRef, useState, type KeyboardEvent, type RefObject } from "react";
import { NotFoundError } from "../api/client";

const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

/**
 * Open/close, Tab focus trap, initial focus (first input), Escape and focus return of a modal
 * `<dialog>`. Spread `dialogProps` on the dialog and use `titleId` for the heading.
 */
export function useDialogShell(open: boolean, onClose: () => void) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      dialog.querySelector<HTMLElement>("input")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const dialogProps = {
    ref: dialogRef as RefObject<HTMLDialogElement>,
    "aria-labelledby": titleId,
    onKeyDown: (event: KeyboardEvent<HTMLDialogElement>) => {
      if (event.key !== "Tab") {
        return;
      }
      const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
      const first = items[0];
      const last = items[items.length - 1];
      if (!first || !last) {
        return;
      }
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    },
    onCancel: (event: { preventDefault: () => void }) => {
      event.preventDefault();
      onClose();
    },
    onClose: () => {
      if (open) {
        onClose();
      }
    },
  };

  return { titleId, dialogProps };
}

/** What an edit wrapper holds after a read. `version` is bumped on every re-read after a 412. */
export interface Loaded<T> {
  data: T;
  version: number;
  conflict: boolean;
}

interface EditLoaderOptions<T> {
  id: string;
  /** Rejects with NotFoundError when the entity is gone. */
  load: (id: string) => Promise<T>;
  /** The entity does not exist any more (called before `onClose`). */
  onGone?: () => void;
  onClose: () => void;
}

/**
 * Load/gone/conflict handling of the `Edit*` wrappers: reads the entity, closes the dialog (after
 * `onGone`) on 404 and shows a failure for any other error. `afterSubmit` handles the result of a
 * save: `gone` closes, `conflict` re-reads and remounts the form with the fresh values.
 */
export function useEditLoader<T>({ id, load, onGone, onClose }: EditLoaderOptions<T>) {
  const [loaded, setLoaded] = useState<Loaded<T> | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const mounted = useRef(true);
  const loadRef = useRef(load);
  const goneRef = useRef(onGone);
  const closeRef = useRef(onClose);
  useEffect(() => {
    loadRef.current = load;
    goneRef.current = onGone;
    closeRef.current = onClose;
  });

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const gone = () => {
    goneRef.current?.();
    closeRef.current();
  };

  useEffect(() => {
    let cancelled = false;
    loadRef.current(id).then(
      (data) => {
        if (!cancelled) {
          setLoaded({ data, version: 0, conflict: false });
        }
      },
      (error: unknown) => {
        if (cancelled) {
          return;
        }
        if (error instanceof NotFoundError) {
          gone();
        } else {
          setLoadFailed(true);
        }
      },
    );
    return () => {
      cancelled = true;
    };
  }, [id]);

  const afterSubmit = async <R extends { kind: string }>(
    result: R,
    current: Loaded<T>,
  ): Promise<R | { kind: "gone" } | { kind: "failed" }> => {
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      try {
        const fresh = await load(id);
        if (mounted.current) {
          setLoaded({ data: fresh, version: current.version + 1, conflict: true });
        }
        // The form is remounted with the current values; nothing left to report.
        return result;
      } catch (error) {
        if (error instanceof NotFoundError) {
          gone();
          return { kind: "gone" };
        }
        return { kind: "failed" };
      }
    }
    return result;
  };

  return { loaded, loadFailed, afterSubmit };
}
