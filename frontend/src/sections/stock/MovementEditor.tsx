import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { Link, useBlocker, useLocation, useNavigate } from "react-router";
import { ConflictError, ValidationError, type ApiClient } from "../../api/client";
import { Badge } from "../../components/Badge";
import { formatDate } from "../../components/formatStamp";
import type { StatusMessage } from "../../components/StatusBar";
import { useDecimalConfirm } from "../../components/useDecimalConfirm";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { readPrintDialog } from "../labels/printDialogRestore";
import { usePrintAvailability } from "../printers/usePrintAvailability";
import { ArticleLookupField } from "./ArticleLookupField";
import type { ArticlePrefill } from "./CreateArticlePrompt";
import { EditorActionBar } from "./EditorActionBar";
import { EditorDialogs } from "./EditorDialogs";
import {
  articleInactiveProblems,
  commissionArticleProblems,
  cellKey,
  countsAt,
  lineTotal,
  newLine,
  problemText,
  problemsFromServer,
  readCell,
  toEditorState,
  validate,
  vendorMismatchProblems,
  emptyState,
  type EditorArticle,
  type HeaderPatch,
  type Problem,
} from "./movementDocument";
import type { MovementEditorAction } from "./movementEditorReducer";
import { movementKinds, type FinalizeNames } from "./movementKinds";
import { movementName } from "./movementName";
import { MovementLines } from "./MovementLines";
import type {
  ArticleLookupResult,
  EditableMovementType,
  LocationRef,
  LookupArticle,
  MovementReason,
  MovementStamp,
  StockMovement,
  StockMovementDocument,
  VendorRef,
} from "./types";
import { useAddArticleOnReturn } from "./useAddArticleOnReturn";
import { useAutosave } from "./useAutosave";
import { useEditorDocument } from "./useEditorDocument";
import { useFinalizeFlow } from "./useFinalizeFlow";
import styles from "./MovementEditorPage.module.css";

export const LIST = "/start/lagerbewegungen";

export interface MovementEditorProps {
  api: ApiClient;
  /** The type of a movement that was not saved yet; a stored movement brings its own. */
  type: EditableMovementType;
  movement: StockMovement | null;
  vendors: VendorRef[];
  locations: LocationRef[];
  reasons: MovementReason[];
  setMessage: (message: StatusMessage | null) => void;
  /** The first save created the draft (the page must not load it again). */
  onCreated: (id: string) => void;
  /** The movement was booked; the page shows it as finalized. */
  onFinalized: (movement: StockMovement) => void;
  /** Answers the refusals of a draft (412, 404, `notDraft`); `true` when the page has handled them. */
  onRefusal: (error: unknown) => boolean;
  /** Reads the movement reasons again (a `directionNotAllowed` refusal: the client check must match the server). */
  onReasonsStale: () => void;
}

export function MovementEditor({
  api,
  type,
  movement,
  vendors,
  locations,
  reasons,
  setMessage,
  onCreated,
  onFinalized,
  onRefusal,
  onReasonsStale,
}: MovementEditorProps) {
  const navigate = useNavigate();
  const session = useSession();
  const rootRef = useRef<HTMLDivElement>(null);
  /** The address the editor navigates to itself (the first save moves the route to the draft); the leave guard lets it pass. */
  const ownNavigation = useRef<string | null>(null);
  const [stamps, setStamps] = useState<{
    created: MovementStamp;
    lastChanged: MovementStamp;
  } | null>(movement ? { created: movement.created, lastChanged: movement.lastChanged } : null);

  const [initial] = useState(() => (movement ? toEditorState(movement) : emptyState(type)));
  const decimals = useDecimalConfirm();
  const { isConfirmed, markConfirmed } = decimals;
  const {
    state,
    stateRef,
    serverProblems,
    setServerProblems,
    commit,
    apply: applyToDocument,
  } = useEditorDocument(initial, isConfirmed);
  /**
   * Lines of the last document the server confirmed (the loaded draft at first). The header stays locked while it had lines:
   * the server compares with the stored draft, so removing the last line unlocks only once the empty draft is stored.
   */
  const [savedLineCount, setSavedLineCount] = useState(movement?.lines.length ?? 0);
  const [createdId, setCreatedId] = useState<string | null>(null);
  const [showProblems, setShowProblems] = useState(false);
  const [problemFocus, setProblemFocus] = useState(0);
  const [focusRequest, setFocusRequest] = useState<{ lineId: string; nonce: number } | null>(null);
  const focusNonce = useRef(0);
  const [removal, setRemoval] = useState<{ locationId: string; count: number } | null>(null);
  /** The hint under "Abschließen" that names what is still missing. */
  const finalizeHintId = useId();
  // "Alle Etiketten drucken" left for the printer page is opened again on return (printDialogRestore.ts).
  const location = useLocation();
  const [restoringBulk] = useState(() => readPrintDialog("bulk", location.pathname) !== null);
  const [printingAll, setPrintingAll] = useState(restoringBulk);
  const printHintId = useId();
  const printAvailability = usePrintAvailability();

  const kind = movementKinds[state.type];
  const draftId = movement?.id ?? createdId;
  // A revert draft is titled after the movement it reverts (US7).
  const revertOf = movement?.reverts ?? null;

  /** The server found lines whose article belongs to another vendor than the delivery's (save or finalize). */
  const markVendorMismatch = (lineIds: readonly string[]) => {
    const vendorName = vendors.find((v) => v.id === stateRef.current.vendorId)?.name ?? "";
    setServerProblems(vendorMismatchProblems(lineIds, vendorName));
    setMessage({ tone: "error", text: t("stock.error.checkMarked") });
  };

  /** The server found lines with a deactivated article (save or finalize). */
  const markArticleInactive = (lineIds: readonly string[]) => {
    setServerProblems(articleInactiveProblems(lineIds));
    setMessage({ tone: "error", text: t("stock.error.checkMarked") });
  };

  /** The server found lines with commission goods (save or finalize, feature 017 FR-016): said at the lines, like the inactive ones. */
  const markCommissionArticle = (lineIds: readonly string[]) => {
    setServerProblems(commissionArticleProblems(lineIds));
    setMessage({ tone: "error", text: t("stock.error.checkMarked") });
  };

  const autosave = useAutosave<StockMovementDocument>({
    type: state.type,
    client: api,
    draftId: movement?.id ?? null,
    etag: movement?.etag ?? null,
    onCreated: (id) => {
      setCreatedId(id);
      onCreated(id);
      // The same page, now at the draft's address: no extra history entry, the focus stays where it is.
      ownNavigation.current = `${LIST}/${id}`;
      void navigate(`${LIST}/${id}`, { replace: true });
    },
    onSaved: ({ data, document }) => {
      setSavedLineCount((document as StockMovementDocument).lines.length);
      if (data?.created && data.lastChanged) {
        setStamps({ created: data.created, lastChanged: data.lastChanged });
      }
      // The stock the server reports for the lines goes into the lines; the text the user typed stays.
      if (data) {
        const available = new Map(
          data.lines.map(
            (line) => [line.id, line.available == null ? null : Number(line.available)] as const,
          ),
        );
        commit({ type: "mergeAvailable", available });
      }
    },
    onError: (error) => {
      if (error instanceof ConflictError && error.code === "articleInactive") {
        // Like vendorMismatch: said at the lines, no retry until the document changes.
        markArticleInactive(error.lineIds ?? []);
        return true;
      }
      if (error instanceof ConflictError && error.code === "commissionArticle") {
        // Like articleInactive: said at the lines, no retry until the document changes.
        markCommissionArticle(error.lineIds ?? []);
        return true;
      }
      if (error instanceof ConflictError && error.code === "vendorMismatch") {
        // Said at the lines; the document is not sent again until it changes (no retry), and "Abschließen" stays disabled.
        markVendorMismatch(error.lineIds ?? []);
        return true;
      }
      if (error instanceof ValidationError) {
        const found = problemsFromServer(
          error.errors,
          stateRef.current.lines.map((line) => line.id),
        );
        if (found.length > 0) setServerProblems(found);
      }
      return onRefusal(error);
    },
  });
  const { change, dirty } = autosave;

  // Leaving with unsaved changes: the browser asks (useAutosave) and this dialog asks for in-app navigation.
  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) =>
      dirty &&
      currentLocation.pathname !== nextLocation.pathname &&
      nextLocation.pathname !== ownNavigation.current,
  );

  /** Changes the state and hands the new document to autosave (research R4). */
  const apply = useCallback(
    (action: MovementEditorAction) => applyToDocument(action, change),
    [applyToDocument, change],
  );

  // Counts the server holds count as confirmed: a reload never asks again. Done before the first render, so `validate` sees them.
  useState(() => {
    for (const line of initial.lines) {
      for (const [locationId, text] of Object.entries(line.counts)) {
        const cell = readCell(text);
        if (cell.kind === "value") markConfirmed(cellKey(line.id, locationId), cell.value);
      }
    }
    return true;
  });

  const names = useMemo(() => {
    const map = new Map<string, string>();
    for (const location of locations) map.set(location.id, location.name);
    for (const location of movement?.locations ?? []) map.set(location.id, location.name);
    return map;
  }, [locations, movement]);
  const locationName = useCallback((locationId: string) => names.get(locationId) ?? "", [names]);

  const typeName = t(`stock.type.${state.type}`);
  // A saved draft is named by type and creation time; before the first save the page has the title of its entry.
  const movementTitle = stamps ? movementName(state.type, stamps.created.at) : null;
  const title =
    revertOf !== null
      ? t("stock.revert.title", { title: movementName(revertOf.type, revertOf.createdAt) })
      : (movementTitle ?? (kind ? t(kind.titleKey) : typeName));

  // The shell sets the title from the route; the movement's name comes later and wins (effects run after the shell's).
  useEffect(() => {
    queueMicrotask(() => {
      document.title = `${title} – KILIAN`;
    });
  }, [title]);

  const focusLine = useCallback((lineId: string) => {
    focusNonce.current += 1;
    setFocusRequest({ lineId, nonce: focusNonce.current });
  }, []);

  const addArticle = useCallback(
    (article: EditorArticle, available: number | null = null) => {
      const current = stateRef.current;
      // A correction may hold the same article once per location (FR-025); other types once.
      const existing = current.lines.find(
        (line) =>
          line.article?.id === article.id &&
          (current.type !== "correction" || line.locationId === current.correctionLocationId),
      );
      if (existing) {
        setMessage({
          tone: "warning",
          text: t("stock.lookup.alreadyListed", { name: article.name }),
        });
        focusLine(existing.id);
        return;
      }
      setMessage(null);
      const line = newLine(article, {
        available,
        locationId: current.type === "correction" ? current.correctionLocationId : "",
      });
      apply({ type: "addLine", line });
      focusLine(line.id);
    },
    [apply, focusLine, setMessage, stateRef],
  );

  useAddArticleOnReturn(api, addArticle, setMessage);

  // After "Abschließen" found problems: the first marked field gets the focus.
  useEffect(() => {
    if (problemFocus === 0) return;
    const root = rootRef.current;
    const marked = root?.querySelector<HTMLElement>('[aria-invalid="true"]');
    (marked ?? root?.querySelector<HTMLElement>('input[inputmode="search"]'))?.focus();
  }, [problemFocus]);

  const flow = useFinalizeFlow({
    api,
    autosave,
    stateRef,
    reasons,
    locationName,
    movementTitle: movementTitle ?? typeName,
    apply,
    setServerProblems,
    setMessage,
    markArticleInactive,
    markCommissionArticle,
    markVendorMismatch,
    showProblems: () => {
      setShowProblems(true);
      setProblemFocus((n) => n + 1);
    },
    onFinalized,
    onRefusal,
    onReasonsStale,
    onDiscarded: (text) => {
      ownNavigation.current = LIST;
      void navigate(LIST, { state: { statusMessage: { tone: "success", text } } });
    },
  });

  if (!kind) {
    // Transfer (US5) and correction (US6) register their kind in movementKinds.tsx.
    return <h1>{title}</h1>;
  }

  const activeLocations = locations.filter((location) => location.isActive);
  if (movement === null && activeLocations.length === 0) {
    return (
      <>
        <h1>{title}</h1>
        <p>{t("stock.noLocations")}</p>
        {session.hasPermission("stockLocations.manage") && (
          <p>
            <Link to="/admin/lagerorte">{t("stock.noLocations.link")}</Link>
          </p>
        )}
      </>
    );
  }

  const complete = kind.isReady(state);
  const clientProblems = validate(state, isConfirmed, reasons);
  // What keeps "Abschließen" disabled: the client checks, and the server's field errors until the document changes.
  const blocking: Problem[] = [...clientProblems, ...serverProblems];
  // The hint names the first client problem. A server field error is already said at its field, so the hint points there.
  const firstClient = clientProblems[0];
  const finalizeHint = firstClient
    ? problemText(firstClient)
    : blocking.length > 0
      ? t("stock.error.checkMarked")
      : null;
  // A change against the reason's direction is said at its line from the start, like the line's other own messages.
  const problems = [
    ...(showProblems
      ? clientProblems
      : clientProblems.filter((p) => p.code === "directionNotAllowed")),
    ...serverProblems,
  ];

  const patchHeader = (patch: HeaderPatch) => apply({ type: "patchHeader", patch });

  const toggleLocation = (locationId: string, checked: boolean) => {
    if (checked) {
      apply({ type: "addLocation", locationId, order: locations.map((l) => l.id) });
      return;
    }
    const count = countsAt(stateRef.current, locationId);
    if (count > 0) setRemoval({ locationId, count });
    else apply({ type: "removeLocation", locationId });
  };

  /** A field of a line changed: a delivery's count, or the transfer's count and the correction's two values (kept in step). */
  const changeCell = (lineId: string, column: string, text: string) =>
    apply({ type: "setCell", lineId, column, text });

  const commitCell = (lineId: string, column: string, input: HTMLInputElement) => {
    const line = stateRef.current.lines.find((l) => l.id === lineId);
    if (!line) return;
    const text =
      stateRef.current.type === "delivery"
        ? (line.counts[column] ?? "")
        : column === "newCount"
          ? line.newCount
          : line.quantity;
    const cell = readCell(text, stateRef.current.type === "correction");
    if (cell.kind !== "value") return;
    const key = cellKey(lineId, column);
    const heldBack = !isConfirmed(key, cell.value);
    decimals.confirm({
      key,
      articleName: line.articleName,
      value: cell.value,
      // A confirmed decimal is released to autosave; whole numbers and known values were sent when they were typed.
      accept: () => {
        if (heldBack) apply({ type: "release" });
      },
      correct: () => {
        input.focus();
        input.select();
      },
    });
  };

  const removeLine = (lineId: string) => {
    apply({ type: "removeLine", lineId });
    // The header unlocks after the empty draft is stored: do not wait for the debounce.
    if (stateRef.current.lines.length === 0) autosave.flush();
  };

  const lookup = (input: string, mode?: "text") => {
    const query = new URLSearchParams({
      input,
      ...kind.lookupParams(stateRef.current),
      ...(mode ? { mode } : {}),
    });
    return api.getJson<ArticleLookupResult>(`/api/articles/lookup?${query}`);
  };

  /** Reactivates a deactivated article chosen in the lookup (C13): its current ETag first, then the status change. */
  const reactivateArticle = async (article: LookupArticle): Promise<boolean> => {
    try {
      const current = await api.send("GET", `/api/articles/${encodeURIComponent(article.id)}`);
      if (!current.etag) return false;
      await api.send("PUT", `/api/articles/${encodeURIComponent(article.id)}/active`, {
        body: { isActive: true },
        etag: current.etag,
      });
      return true;
    } catch {
      return false;
    }
  };

  const createArticle = async (prefill: ArticlePrefill) => {
    // The draft must exist: the article form returns to it.
    const saved = await autosave.settle();
    const id = autosave.draft().id;
    if (!saved || id === null) {
      setMessage({ tone: "error", text: t("common.saveFailed") });
      return;
    }
    // Exactly one preset: the EAN, the name or the manufacturer number that was searched.
    const query = new URLSearchParams({
      vendorId: stateRef.current.vendorId,
      ...("ean" in prefill
        ? { ean: prefill.ean }
        : "name" in prefill
          ? { name: prefill.name }
          : { manufacturerNumber: prefill.manufacturerNumber }),
      returnTo: `${LIST}/${id}`,
    });
    ownNavigation.current = "/artikel/neu";
    void navigate(`/artikel/neu?${query}`);
  };

  const reasonName = reasons.find((reason) => reason.id === state.reasonId)?.name ?? "";

  const { Header } = kind;
  // FR-021a: the bulk print is also offered while the delivery is still a draft, with the counts as entered.
  const canPrintAll = state.type === "delivery" && session.hasPermission("labels.print");
  const printLines = state.lines.flatMap((line) =>
    line.article
      ? [
          {
            id: line.id,
            articleId: line.article.id,
            articleName: line.articleName,
            quantity: lineTotal(line, state.locationIds),
            mainEan: line.article.mainEan ?? null,
          },
        ]
      : [],
  );
  const anyEan = printLines.some((line) => line.mainEan !== null);
  // ui-routes "Print actions (changed)": no EAN or no printer that can print says why.
  const printHint = !anyEan ? t("labels.bulk.noEan") : printAvailability.hint;

  return (
    <div ref={rootRef} className={styles.editor}>
      <h1>
        {revertOf !== null ? (
          <Link to={`/start/lagerbewegungen/${revertOf.id}`} className={styles.revertLink}>
            {title}
          </Link>
        ) : (
          title
        )}
        {draftId !== null && stamps && (
          <>
            {" "}
            <Badge tone="info">{t("stock.status.draft")}</Badge>
          </>
        )}
      </h1>
      {draftId !== null && stamps && (
        <p className={styles.stamp}>
          {t("stock.draft.stamp", {
            startedBy: stamps.created.by,
            startedDate: formatDate(stamps.created.at),
            changedBy: stamps.lastChanged.by,
            changedDate: formatDate(stamps.lastChanged.at),
          })}
        </p>
      )}
      <Header
        state={state}
        vendors={vendors}
        locations={locations}
        reasons={reasons}
        canManageReasons={session.hasPermission("movementReasons.manage")}
        revert={revertOf !== null}
        disabled={false}
        locked={state.lines.length > 0 || savedLineCount > 0}
        problems={problems.filter((p) => p.code === "incomplete" || p.code === "reasonNotAllowed")}
        onChange={patchHeader}
        onToggleLocation={toggleLocation}
      />
      <ArticleLookupField
        onLookup={lookup}
        onAdd={(article) =>
          addArticle(
            {
              id: article.id,
              name: article.name,
              isActive: article.isActive,
              mainEan: article.mainEan,
            },
            article.stockAtLocation ?? null,
          )
        }
        onReactivate={session.hasPermission("articles.edit") ? reactivateArticle : undefined}
        onCreate={kind.canCreateArticle ? (prefill) => void createArticle(prefill) : undefined}
        vendorName={vendors.find((v) => v.id === state.vendorId)?.name}
        stockOf={kind.stockOf}
        disabledReason={complete ? undefined : t(kind.incompleteHint)}
        // Once the header is complete the scanner field is where the work continues.
        // eslint-disable-next-line jsx-a11y/no-autofocus
        autoFocus={complete}
      />
      <MovementLines
        state={state}
        locationName={locationName}
        problems={problems.filter((p) => p.code !== "incomplete" && p.code !== "reasonNotAllowed")}
        focusRequest={focusRequest}
        onCellChange={changeCell}
        onCellCommit={commitCell}
        onRemove={removeLine}
        onPrintMessage={setMessage}
      />

      <EditorActionBar
        status={autosave.status}
        onRetry={autosave.retry}
        canPrintAll={canPrintAll}
        printAllDisabled={!anyEan || !printAvailability.anyAvailable}
        printHint={printHint}
        printHintId={printHintId}
        onPrintAll={() => setPrintingAll(true)}
        canDiscard={draftId !== null}
        onDiscard={() => flow.setDiscardOpen(true)}
        finalizeDisabled={blocking.length > 0}
        finalizeHint={finalizeHint}
        finalizeHintId={finalizeHintId}
        onFinalize={() => flow.setFinalizeOpen(true)}
      />

      {decimals.dialog}
      <EditorDialogs
        locationName={locationName}
        setMessage={setMessage}
        bulkPrint={{
          open: printingAll,
          restoring: restoringBulk,
          lines: printLines,
          onClose: () => setPrintingAll(false),
        }}
        blocker={blocker}
        removal={removal}
        onCancelRemoval={() => setRemoval(null)}
        onConfirmRemoval={() => {
          if (removal) apply({ type: "removeLocation", locationId: removal.locationId });
          setRemoval(null);
        }}
        refusal={flow.refusal}
        lines={state.lines}
        onCheckRefusal={() => flow.setRefusal(null)}
        onRecalculate={flow.recalculate}
        finalize={{
          open: flow.finalizeOpen,
          type: state.type,
          summary: kind.finalizeSummary(state, {
            locationName,
            reasonName,
          } satisfies FinalizeNames),
          onCancel: () => flow.setFinalizeOpen(false),
          onConfirm: flow.finalize,
        }}
        discard={{
          open: flow.discardOpen,
          title: movementTitle ?? typeName,
          onCancel: () => flow.setDiscardOpen(false),
          onConfirm: flow.discard,
        }}
      />
    </div>
  );
}
