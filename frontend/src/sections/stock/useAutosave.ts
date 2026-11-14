import { useCallback, useEffect, useRef, useState } from "react";
import type { ApiClient } from "../../api/client";
import type { EditableMovementType, StockMovement } from "./types";

/** A change is saved this long after the last one (research R4). */
export const AUTOSAVE_DEBOUNCE_MS = 700;
/** Under continuous changes the save happens at the latest this long after the first unsaved one. */
export const AUTOSAVE_MAX_WAIT_MS = 1500;

export type AutosaveStatus = "idle" | "saving" | "saved" | "error";

export interface AutosaveOptions {
  /** Sent with the first save, which creates the draft. */
  type: EditableMovementType;
  client: ApiClient;
  /** The stored draft this editor starts with; `null` for a movement that was not saved yet. */
  draftId: string | null;
  /** The ETag that belongs to `draftId`. The hook tracks later ETags itself; a changed prop replaces them. */
  etag: string | null;
  /** The first save created the draft: the editor replaces the route with the draft's address. */
  onCreated: (id: string) => void;
  /** After every successful save, with the answer of the server. The editor's own state stays authoritative. */
  onSaved?: (result: {
    data: StockMovement | undefined;
    etag: string | null;
    /** The document that was stored by this save (not the server's answer). */
    document: object;
  }) => void;
  /**
   * A save failed. Return `true` when the caller handled it (412, 404 and `notDraft` replace the editor's state): the unsent
   * document is dropped and the status goes back to "idle". Anything else shows "error" and keeps the document for `retry`.
   */
  onError?: (error: unknown) => boolean;
}

export interface Autosave<D extends object> {
  status: AutosaveStatus;
  /** Hands over the whole document as it is now; it is saved after the debounce. The newest document always wins. */
  change: (document: D) => void;
  /**
   * Sends the waiting document now instead of after the debounce. With a request in flight it follows as soon as that one
   * returns (never two at once). Without a waiting document it does nothing.
   */
  flush: () => void;
  /** Sends the newest document again at once (after "Nicht gespeichert"). */
  retry: () => void;
  /**
   * Saves everything that is still waiting and resolves once nothing is pending or in flight: `true` when the last save worked.
   * Used before finalizing and before leaving for the article form.
   */
  settle: () => Promise<boolean>;
  /** The draft as the server knows it now: its id (after the first save) and the last ETag. */
  draft: () => { id: string | null; etag: string | null };
  /** Forgets unsent changes and takes id and ETag from the options again (after the editor was reloaded). */
  reset: () => void;
  /** True while changes are unsaved: waiting, in flight or failed. For the leave guard. */
  dirty: boolean;
}

interface Core {
  id: string | null;
  etag: string | null;
  /** The newest document that was not sent yet. */
  pending: object | null;
  inFlight: Promise<void> | null;
  timer: ReturnType<typeof setTimeout> | null;
  /** When the unsaved burst started, for the maximum wait. */
  burstStart: number;
  /** The timer ran out while a request was in flight: send as soon as it returns. */
  due: boolean;
  failed: boolean;
}

/**
 * Autosave of a movement draft (research R4). The first change creates the draft (`POST`), later ones replace it as a whole
 * (`PUT` with the last ETag). Changes are debounced (700 ms, at most 1.5 s under continuous changes); never more than one
 * request is in flight, so a user never conflicts with themselves, and a network error keeps the newest document for `retry`.
 * The hook knows nothing about the document: deliveries, transfers and corrections use it unchanged.
 */
export function useAutosave<D extends object = object>(options: AutosaveOptions): Autosave<D> {
  const optionsRef = useRef(options);
  const core = useRef<Core>({
    id: options.draftId,
    etag: options.etag,
    pending: null,
    inFlight: null,
    timer: null,
    burstStart: 0,
    due: false,
    failed: false,
  });
  const mounted = useRef(false);
  const [status, setStatus] = useState<AutosaveStatus>("idle");

  useEffect(() => {
    optionsRef.current = options;
  });

  useEffect(() => {
    mounted.current = true;
    const state = core.current;
    return () => {
      mounted.current = false;
      if (state.timer !== null) clearTimeout(state.timer);
    };
  }, []);

  // A reloaded draft brings its own id and ETag.
  useEffect(() => {
    core.current.id = options.draftId;
    core.current.etag = options.etag;
  }, [options.draftId, options.etag]);

  const dirty = status === "saving" || status === "error";

  // Leaving the page with unsaved changes asks the browser first (the router blocker is the page's part, see the editor).
  useEffect(() => {
    if (!dirty) return;
    const warn = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  const show = useCallback((next: AutosaveStatus) => {
    if (mounted.current) setStatus(next);
  }, []);

  const clearTimer = useCallback(() => {
    const state = core.current;
    if (state.timer !== null) {
      clearTimeout(state.timer);
      state.timer = null;
    }
  }, []);

  const send = useCallback(async (document: object) => {
    const state = core.current;
    const { client, type, onCreated, onSaved } = optionsRef.current;
    const creating = state.id === null;
    const result = creating
      ? await client.send<StockMovement>("POST", "/api/stock-movements", {
          body: { type, ...document },
        })
      : await client.send<StockMovement>("PUT", `/api/stock-movements/${state.id}`, {
          body: document,
          ...(state.etag !== null ? { etag: state.etag } : {}),
        });
    state.etag = result.etag ?? result.data?.etag ?? state.etag;
    if (creating && result.data?.id) {
      state.id = result.data.id;
      onCreated(result.data.id);
    }
    onSaved?.({ data: result.data, etag: state.etag, document });
  }, []);

  const run = useCallback(() => {
    const state = core.current;
    clearTimer();
    if (state.inFlight !== null || state.pending === null) return;
    const document = state.pending;
    state.pending = null;
    state.due = false;
    state.failed = false;
    show("saving");
    state.inFlight = (async () => {
      try {
        await send(document);
      } catch (error) {
        state.failed = true;
        if (optionsRef.current.onError?.(error) === true) {
          state.pending = null;
          state.failed = false;
          state.inFlight = null;
          show("idle");
          return;
        }
        // The newest document wins; without a newer one the failed one is kept for `retry`.
        state.pending ??= document;
        state.inFlight = null;
        show("error");
        return;
      }
      state.inFlight = null;
      if (state.pending !== null) {
        // Changes arrived while this request was in flight: they go out now when their time is up, else with their timer.
        if (state.due) run();
        return;
      }
      show("saved");
    })();
  }, [clearTimer, send, show]);

  const change = useCallback(
    (document: D) => {
      const state = core.current;
      state.pending = document;
      show("saving");
      const now = Date.now();
      if (state.timer === null) state.burstStart = now;
      else clearTimeout(state.timer);
      const delay = Math.max(
        0,
        Math.min(AUTOSAVE_DEBOUNCE_MS, state.burstStart + AUTOSAVE_MAX_WAIT_MS - now),
      );
      state.timer = setTimeout(() => {
        state.timer = null;
        if (state.inFlight !== null) {
          state.due = true;
          return;
        }
        run();
      }, delay);
    },
    [run, show],
  );

  const retry = useCallback(() => run(), [run]);

  const flush = useCallback(() => {
    const state = core.current;
    if (state.pending === null) return;
    if (state.inFlight !== null) {
      state.due = true;
      return;
    }
    run();
  }, [run]);

  const settle = useCallback(async () => {
    const state = core.current;
    for (;;) {
      if (state.inFlight !== null) {
        await state.inFlight;
        if (state.failed) return false;
        continue;
      }
      if (state.pending !== null) {
        run();
        if (state.inFlight === null) return false;
        continue;
      }
      return !state.failed;
    }
  }, [run]);

  const draft = useCallback(() => ({ id: core.current.id, etag: core.current.etag }), []);

  const reset = useCallback(() => {
    const state = core.current;
    clearTimer();
    state.pending = null;
    state.due = false;
    state.failed = false;
    state.id = optionsRef.current.draftId;
    state.etag = optionsRef.current.etag;
    show("idle");
  }, [clearTimer, show]);

  return {
    status,
    change,
    flush,
    retry,
    settle,
    draft,
    reset,
    dirty,
  };
}
