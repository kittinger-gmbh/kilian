import {
  useCallback,
  useEffect,
  useState,
  type Dispatch,
  type RefObject,
  type SetStateAction,
} from "react";
import { ConflictError, NotFoundError, PreconditionFailedError } from "../../api/client";
import type { StatusMessage } from "../../components/StatusBar";
import { playError } from "../../components/camera/feedbackTones";
import { t } from "../../i18n/de";
import { formatQuantity } from "../../lib/formatQuantity";
import type { Article } from "../articles/types";
import { lookupArticle, type Lookup, type Manual } from "./captureLookup";
import type { CountInput, CountSaveResult } from "./CountDialog";
import { useInventoryApi } from "./runApi";
import type { useEntries } from "./useEntries";
import type {
  InventoryArticle,
  InventoryEntry,
  InventoryEntryCreate,
  InventoryEntryInput,
  InventoryEntrySaved,
} from "./types";

interface ManualCaptureOptions {
  runId: string;
  entries: ReturnType<typeof useEntries>;
  reloadRun: () => void;
  setMessage: Dispatch<SetStateAction<StatusMessage | null>>;
  setClosedLocally: (closed: boolean) => void;
  restoreFocus: () => void;
  /** Set while a camera session in manual mode runs; a failed lookup ends it. */
  cameraSessionRef: RefObject<boolean>;
}

/**
 * The manual mode of the capture page: the dialog state ({@link Manual}), the article lookup and the writes of the count,
 * edit and delete dialogs against the run's entries.
 */
export function useManualCapture({
  runId: id,
  entries,
  reloadRun,
  setMessage,
  setClosedLocally,
  restoreFocus,
  cameraSessionRef,
}: ManualCaptureOptions) {
  const { addSaved } = entries;
  // Manual mode: Enter looks the input up; a found article opens the count dialog, anything else the no-match dialog.
  const api = useInventoryApi();
  const [manual, setManual] = useState<Manual>({ step: "idle" });
  const closeManual = useCallback(() => setManual({ step: "idle" }), []);
  // Focus returns to the scanner field whenever a dialog closes (research R10).
  useEffect(() => {
    if (manual.step === "idle") {
      restoreFocus();
    }
  }, [manual.step, restoreFocus]);

  const applyLookup = (lookup: Lookup, input: string) => {
    if (lookup.kind === "found") {
      setManual({ step: "count", article: lookup.article });
      return;
    }
    playError();
    if (lookup.kind === "miss") {
      setManual(
        lookup.code === "invalidEan"
          ? { step: "noMatch", kind: "text", input }
          : { step: "noMatch", kind: "ean", input: lookup.ean ?? input },
      );
      return;
    }
    cameraSessionRef.current = false;
    setMessage({
      tone: "error",
      text: lookup.network ? t("error.network.body") : t("inventory.capture.lookupFailed"),
    });
  };

  const onManualInput = (input: string) => {
    void lookupArticle(api, id, `ean=${encodeURIComponent(input)}`).then((lookup) =>
      applyLookup(lookup, input),
    );
  };

  /** "Auswählen" in the advanced search: the picked article is looked up by its id and counted. */
  const onPick = (article: Article) => {
    setManual({ step: "idle" });
    void lookupArticle(api, id, `articleId=${encodeURIComponent(article.id)}`).then((lookup) =>
      applyLookup(lookup, article.name),
    );
  };

  /**
   * A refused or failed entry write: a stale article stays in the count dialog with its current valuation; a changed or
   * gone entry or run closes the dialog and the page reads them again; a closed run turns the page read-only.
   */
  const entryWriteFailed = (error: unknown): CountSaveResult => {
    if (
      error instanceof PreconditionFailedError &&
      error.refusal === "articleChanged" &&
      error.current
    ) {
      const current = error.current as InventoryArticle;
      setManual((step) =>
        step.step === "count" || step.step === "edit" ? { ...step, article: current } : step,
      );
      return { kind: "articleChanged", article: current };
    }
    if (error instanceof PreconditionFailedError || error instanceof NotFoundError) {
      setManual({ step: "idle" });
      setMessage({ tone: "warning", text: t("inventory.conflict") });
      reloadRun();
      entries.reload();
      return { kind: "failed" };
    }
    if (error instanceof ConflictError && error.code === "notOpen") {
      setClosedLocally(true);
      setManual({ step: "idle" });
      setMessage({ tone: "error", text: t("inventory.refusal.notOpen") });
    }
    // Commission goods are not counted (FR-017), also from the advanced search: the count dialog closes and says why.
    if (error instanceof ConflictError && error.code === "commissionArticle") {
      setManual({ step: "idle" });
      setMessage({
        tone: "error",
        text: t("inventory.refusal.commission", { name: error.articleName ?? "" }),
      });
    }
    return { kind: "failed" };
  };

  const saveCount = async (
    article: InventoryArticle,
    input: CountInput,
  ): Promise<CountSaveResult> => {
    const body: InventoryEntryCreate = {
      id: crypto.randomUUID(),
      articleId: article.id,
      quantity: input.quantity,
      valuation: input.valuation,
      rememberValuation: input.rememberValuation,
      articleEtag: article.etag,
    };
    try {
      const { data } = await api.send<InventoryEntrySaved>(
        "POST",
        `/api/inventory-runs/${encodeURIComponent(id)}/entries`,
        { body },
      );
      if (!data) {
        return { kind: "failed" };
      }
      addSaved(data);
      if (data.revaluedCount > 0) {
        // Remembering the valuation revalued other rows: read the list again so they show the new value.
        entries.reload();
      }
      return { kind: "saved", revaluedCount: data.revaluedCount };
    } catch (error) {
      return entryWriteFailed(error);
    }
  };

  const entryUrl = (entry: InventoryEntry) =>
    `/api/inventory-runs/${encodeURIComponent(id)}/entries/${encodeURIComponent(entry.id)}`;

  /** Edit mode: `PUT` with the entry's ETag; the list is read again so the row shows the new values. */
  const saveEdit = async (
    entry: InventoryEntry,
    article: InventoryArticle,
    input: CountInput,
  ): Promise<CountSaveResult> => {
    const body: InventoryEntryInput = {
      quantity: input.quantity,
      valuation: input.valuation,
      rememberValuation: input.rememberValuation,
      articleEtag: article.etag,
    };
    try {
      const { data } = await api.send<InventoryEntrySaved>("PUT", entryUrl(entry), {
        body,
        etag: entry.etag,
      });
      if (!data) {
        return { kind: "failed" };
      }
      entries.reload();
      return { kind: "saved", revaluedCount: data.revaluedCount };
    } catch (error) {
      return entryWriteFailed(error);
    }
  };

  /** Runs after the confirmation; resolves `true` when the request failed and the dialog stays open (retry possible). */
  const confirmDelete = async (entry: InventoryEntry): Promise<boolean> => {
    try {
      await api.send("DELETE", entryUrl(entry), { etag: entry.etag });
    } catch (error) {
      if (
        error instanceof PreconditionFailedError ||
        error instanceof NotFoundError ||
        (error instanceof ConflictError && error.code === "notOpen")
      ) {
        entryWriteFailed(error);
        return false;
      }
      return true;
    }
    setManual({ step: "idle" });
    setMessage({
      tone: "success",
      text: t("inventory.capture.deleted", {
        name: entry.article.name,
        count: formatQuantity(entry.quantity),
      }),
    });
    entries.reload();
    return false;
  };

  /** The edit action: the article is read by id (`GET …/lookup?articleId=`), then the count dialog opens with the entry. */
  const startEdit = (entry: InventoryEntry) => {
    void lookupArticle(api, id, `articleId=${encodeURIComponent(entry.article.id)}`).then(
      (lookup) => {
        if (lookup.kind === "found") {
          setManual({ step: "edit", article: lookup.article, entry });
          return;
        }
        setMessage({
          tone: "error",
          text:
            lookup.kind === "failed" && lookup.network
              ? t("error.network.body")
              : t("inventory.capture.lookupFailed"),
        });
      },
    );
  };

  return {
    manual,
    setManual,
    closeManual,
    onManualInput,
    onPick,
    saveCount,
    saveEdit,
    confirmDelete,
    startEdit,
  };
}
