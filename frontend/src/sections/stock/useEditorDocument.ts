import { useCallback, useRef, useState } from "react";
import { toDocument, type EditorState, type IsConfirmed, type Problem } from "./movementDocument";
import { movementEditorReducer, type MovementEditorAction } from "./movementEditorReducer";
import type { StockMovementDocument } from "./types";

/**
 * The document the editor holds: the state (kept in a ref as well, so handlers see the newest value before a render), the field
 * errors of the last refused save, and the last document handed to autosave.
 */
export function useEditorDocument(initial: EditorState, isConfirmed: IsConfirmed) {
  const [state, setState] = useState<EditorState>(initial);
  const stateRef = useRef(initial);
  /** The last document handed to autosave, so changes that do not alter it (a decimal still waiting) cost no request. */
  const [initialJson] = useState(() => JSON.stringify(toDocument(initial, () => true)));
  const pushed = useRef(initialJson);
  /** Field errors of the last refused save or finalize; any change of the document clears them. */
  const [serverProblems, setServerProblems] = useState<Problem[]>([]);

  /** Changes the state only (no autosave, the problems stay). */
  const commit = useCallback((action: MovementEditorAction) => {
    const next = movementEditorReducer(stateRef.current, action);
    stateRef.current = next;
    setState(next);
    return next;
  }, []);

  /** Changes the state and hands the new document to `change` (autosave) when it differs (research R4). */
  const apply = useCallback(
    (action: MovementEditorAction, change: (document: StockMovementDocument) => void) => {
      const next = commit(action);
      setServerProblems((previous) => (previous.length === 0 ? previous : []));
      const document = toDocument(next, isConfirmed);
      const json = JSON.stringify(document);
      if (json !== pushed.current) {
        pushed.current = json;
        change(document);
      }
    },
    [commit, isConfirmed],
  );

  return { state, stateRef, serverProblems, setServerProblems, commit, apply };
}
