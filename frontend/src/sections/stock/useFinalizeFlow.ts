import { useState, type MutableRefObject } from "react";
import { ConflictError, ValidationError, type ApiClient } from "../../api/client";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { problemsFromServer, type EditorState, type Problem } from "./movementDocument";
import type { MovementEditorAction } from "./movementEditorReducer";
import { movementName } from "./movementName";
import type { StockRefusal } from "./StockRefusalDialog";
import type { MovementReason, StockMovement, StockMovementDocument } from "./types";
import type { Autosave } from "./useAutosave";

/** The refusals of finalizing that point at what the user can fix on this page. */
const FIXABLE = new Set(["incomplete", "noLines", "zeroQuantity", "articleDeleted"]);

export interface FinalizeFlowOptions {
  api: ApiClient;
  autosave: Autosave<StockMovementDocument>;
  stateRef: MutableRefObject<EditorState>;
  reasons: MovementReason[];
  locationName: (locationId: string) => string;
  /** What the discard dialog and message call the movement. */
  movementTitle: string;
  apply: (action: MovementEditorAction) => void;
  setServerProblems: (problems: Problem[]) => void;
  setMessage: (message: StatusMessage | null) => void;
  markArticleInactive: (lineIds: readonly string[]) => void;
  /** A finalize that names commission goods (`commissionArticle`, feature 017 FR-016): said at the lines. */
  markCommissionArticle: (lineIds: readonly string[]) => void;
  markVendorMismatch: (lineIds: readonly string[]) => void;
  /** A refusal that points at what the user can fix: show all problems and focus the first. */
  showProblems: () => void;
  onFinalized: (movement: StockMovement) => void;
  onRefusal: (error: unknown) => boolean;
  onReasonsStale: () => void;
  /** The draft was deleted: leave for the list with this message. */
  onDiscarded: (text: string) => void;
}

/** "Abschließen" and "Verwerfen" of a draft: their dialogs, requests and the answers to every refusal of the server. */
export function useFinalizeFlow(options: FinalizeFlowOptions) {
  const { api, autosave, stateRef, reasons, locationName, setMessage, onRefusal } = options;
  const [finalizeOpen, setFinalizeOpen] = useState(false);
  const [discardOpen, setDiscardOpen] = useState(false);
  const [refusal, setRefusal] = useState<StockRefusal | null>(null);

  const finalize = async (): Promise<boolean> => {
    const saved = await autosave.settle();
    const { id, etag } = autosave.draft();
    if (!saved || id === null) return true;
    try {
      const { data } = await api.send<StockMovement>(
        "POST",
        `/api/stock-movements/${id}/finalize`,
        {
          ...(etag ? { etag } : {}),
        },
      );
      if (!data) return true;
      setFinalizeOpen(false);
      setMessage({
        tone: "success",
        text: t("stock.finalized", { title: movementName(data.type, data.created.at) }),
      });
      options.onFinalized(data);
      return false;
    } catch (error) {
      if (error instanceof ConflictError && error.code === "locationInactive") {
        setFinalizeOpen(false);
        const inactive = (error.locationIds ?? []).map(locationName).join(", ");
        setMessage({ tone: "error", text: t("stock.error.locationInactive", { name: inactive }) });
        return false;
      }
      const code = error instanceof ConflictError ? error.code : undefined;
      if (
        error instanceof ConflictError &&
        (code === "insufficientStock" || code === "stockChanged")
      ) {
        setFinalizeOpen(false);
        setRefusal({ code, lines: error.lines ?? [] });
        return false;
      }
      if (error instanceof ValidationError) {
        const found = problemsFromServer(
          error.errors,
          stateRef.current.lines.map((line) => line.id),
        );
        if (found.length > 0) {
          setFinalizeOpen(false);
          options.setServerProblems(found);
          setMessage({ tone: "error", text: t("stock.error.checkMarked") });
          return false;
        }
      }
      if (error instanceof ConflictError && error.code === "articleInactive") {
        setFinalizeOpen(false);
        options.markArticleInactive(error.lineIds ?? []);
        return false;
      }
      if (error instanceof ConflictError && error.code === "commissionArticle") {
        setFinalizeOpen(false);
        options.markCommissionArticle(error.lineIds ?? []);
        return false;
      }
      if (error instanceof ConflictError && error.code === "vendorMismatch") {
        setFinalizeOpen(false);
        options.markVendorMismatch(error.lineIds ?? []);
        return false;
      }
      if (error instanceof ConflictError && error.code === "directionNotAllowed") {
        // The reason's setting changed after this page loaded: the lines it names are marked like the client check would.
        const reasonName = reasons.find((r) => r.id === stateRef.current.reasonId)?.name ?? "";
        const direction = error.direction === "increase" ? "increase" : "decrease";
        setFinalizeOpen(false);
        options.setServerProblems(
          (error.lineIds ?? []).map((lineId) => ({
            code: "directionNotAllowed" as const,
            lineId,
            locationId:
              stateRef.current.lines.find((line) => line.id === lineId)?.enteredAs === "newCount"
                ? "newCount"
                : "quantity",
            direction,
            reasonName,
          })),
        );
        setMessage({ tone: "error", text: t("stock.error.checkMarked") });
        options.onReasonsStale();
        return false;
      }
      if (error instanceof ConflictError && error.code && FIXABLE.has(error.code)) {
        setFinalizeOpen(false);
        options.showProblems();
        setMessage({ tone: "error", text: t("stock.error.checkMarked") });
        return false;
      }
      // 412, 404 and `notDraft` take the draft lifecycle paths (US3); the dialog closes with them.
      if (onRefusal(error)) {
        setFinalizeOpen(false);
        return false;
      }
      return true;
    }
  };

  /** Sends the recalculated lines of a `stockChanged` refusal and finalizes again (the user confirmed the new change). */
  const recalculate = async () => {
    const current = refusal;
    setRefusal(null);
    if (current) {
      const stock = new Map<string, number>();
      const seen = new Set<string>();
      for (const hit of current.lines) {
        // The first hit of a line counts.
        if (seen.has(hit.lineId)) continue;
        seen.add(hit.lineId);
        if (hit.currentStock !== undefined) stock.set(hit.lineId, Number(hit.currentStock));
      }
      options.apply({ type: "recalculate", stock });
    }
    await finalize();
  };

  const discard = async (): Promise<boolean> => {
    const saved = await autosave.settle();
    const { id, etag } = autosave.draft();
    if (!saved || id === null) return true;
    try {
      await api.send("DELETE", `/api/stock-movements/${id}`, { ...(etag ? { etag } : {}) });
    } catch (error) {
      if (onRefusal(error)) {
        setDiscardOpen(false);
        return false;
      }
      return true;
    }
    options.onDiscarded(t("stock.discarded", { title: options.movementTitle }));
    return false;
  };

  return {
    finalizeOpen,
    setFinalizeOpen,
    discardOpen,
    setDiscardOpen,
    refusal,
    setRefusal,
    finalize,
    recalculate,
    discard,
  };
}
