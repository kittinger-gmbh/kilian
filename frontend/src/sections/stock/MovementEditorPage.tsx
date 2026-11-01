import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type ReactNode,
} from "react";
import {
  Link,
  useBlocker,
  useLocation,
  useNavigate,
  useParams,
  useSearchParams,
} from "react-router";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
  type ApiClient,
} from "../../api/client";
import { useAuth } from "../../auth/authContext";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { formatDate } from "../../components/formatStamp";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { ArticleLookupField } from "./ArticleLookupField";
import { FinalizeDialog } from "./FinalizeDialog";
import { MovementDetailsPage } from "./MovementDetailsPage";
import { MovementLines } from "./MovementLines";
import {
  cellKey,
  countsAt,
  emptyState,
  newLine,
  problemsFromServer,
  correctionChange,
  quantityText,
  readCell,
  signedText,
  toDocument,
  toEditorState,
  validate,
  type EditorArticle,
  type EditorLine,
  type EditorState,
  type HeaderPatch,
  type Problem,
} from "./movementDocument";
import { movementKinds, type FinalizeNames } from "./movementKinds";
import { StockRefusalDialog, type StockRefusal } from "./StockRefusalDialog";
import type {
  ArticleLookupResult,
  LocationRef,
  MovementReason,
  MovementStamp,
  MovementType,
  StockMovement,
  StockMovementDocument,
  VendorRef,
} from "./types";
import { useAutosave } from "./useAutosave";
import { useDecimalConfirm } from "./useDecimalConfirm";
import { useMovement } from "./useMovement";
import styles from "./MovementEditorPage.module.css";

const LIST = "/start/lagerbewegungen";
/** The status bar sits above the sticky action bar. */
const STATUS_BAR_OFFSET = "4.5rem";

/** Which type an entry route (`/start/lieferung`, …) starts. */
function typeOfPath(pathname: string): MovementType {
  if (pathname.startsWith("/start/umlagern")) return "transfer";
  if (pathname.startsWith("/start/korrektur")) return "correction";
  return "delivery";
}

type Lists =
  | { status: "loading" }
  | { status: "error" }
  | { status: "ready"; vendors: VendorRef[]; locations: LocationRef[]; reasons: MovementReason[] };

/**
 * The vendors, locations and movement reasons the headers offer (active ones; chosen deactivated ones are added by the header).
 * The reasons are only read by corrections, so their failure does not block the other types.
 */
function useEditorLists(api: ApiClient): Lists {
  const [lists, setLists] = useState<Lists>({ status: "loading" });
  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.getJson<VendorRef[]>("/api/vendors"),
      api.getJson<LocationRef[]>("/api/stock-locations"),
      api.getJson<MovementReason[]>("/api/movement-reasons").catch((): MovementReason[] => []),
    ]).then(
      ([vendors, locations, reasons]) => {
        if (!cancelled) setLists({ status: "ready", vendors, locations, reasons });
      },
      () => {
        if (!cancelled) setLists({ status: "error" });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api]);
  return lists;
}

/**
 * The movement editor (`/start/lieferung`, `/start/umlagern`, `/start/korrektur`, `/start/lagerbewegungen/:id`; ui-routes
 * "Movement editor"). This component loads what is needed and chooses what to show; the editing itself is `MovementEditor`.
 */
export function MovementEditorPage() {
  const navigate = useNavigate();
  const { id } = useParams();
  const { pathname } = useLocation();
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const movement = useMovement(api, id);
  const lists = useEditorLists(api);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);

  /**
   * The refusals of a draft (ui-routes "Conflicts"): 412 shows the current state the server sent, 404 leaves for the list,
   * `notDraft` shows the movement as it is now (finalized). Returns `false` for anything else, which stays with the caller.
   */
  const refusal = useCallback(
    (error: unknown): boolean => {
      if (error instanceof PreconditionFailedError) {
        const current = error.current as StockMovement | undefined;
        if (current) movement.replace(current);
        else movement.reload();
        setMessage({
          tone: "warning",
          text: t("stock.conflict.changed", { by: current?.lastChanged.by ?? "" }),
        });
        return true;
      }
      if (error instanceof NotFoundError) {
        void navigate(LIST, { state: { statusMessage: { tone: "error", text: t("stock.gone") } } });
        return true;
      }
      if (error instanceof ConflictError && error.code === "notDraft") {
        movement.reload();
        setMessage({ tone: "warning", text: t("stock.conflict.finalized") });
        return true;
      }
      return false;
    },
    [movement, navigate, setMessage],
  );

  const { state } = movement;
  let body: ReactNode;
  if (state.status === "gone") {
    body = (
      <>
        <h1>{t("stock.movement.title")}</h1>
        <p role="alert" className={styles.error}>
          {t("stock.gone")}
        </p>
      </>
    );
  } else if (state.status === "ready" && state.movement.status === "finalized") {
    // A finalized movement shows its details page (US7); the details need none of the editor's lists.
    body = <MovementDetailsPage movement={state.movement} />;
  } else if (state.status === "error" || lists.status === "error") {
    body = (
      <>
        <h1>{t("stock.movement.title")}</h1>
        <p role="alert" className={styles.error}>
          {t("error.network.body")}
        </p>
      </>
    );
  } else if (state.status === "loading" || lists.status === "loading") {
    body = (
      <>
        <h1>{t("stock.movement.title")}</h1>
        <p>{t("loading")}</p>
      </>
    );
  } else {
    body = (
      <MovementEditor
        key={movement.key}
        api={api}
        type={typeOfPath(pathname)}
        movement={state.status === "ready" ? state.movement : null}
        vendors={lists.vendors}
        locations={lists.locations}
        reasons={lists.reasons}
        setMessage={setMessage}
        onCreated={movement.markCreated}
        onFinalized={movement.replace}
        onRefusal={refusal}
      />
    );
  }

  return (
    <section
      className={styles.page}
      style={{ "--status-bar-offset": STATUS_BAR_OFFSET } as CSSProperties}
    >
      {body}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}

interface MovementEditorProps {
  api: ApiClient;
  /** The type of a movement that was not saved yet; a stored movement brings its own. */
  type: MovementType;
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
}

/**
 * A typed field of a transfer or correction line. A correction keeps its two values in step: a typed new count gives the change
 * from the stock it is entered against, a typed change gives the new count.
 */
function typeField(type: MovementType, line: EditorLine, column: string, text: string): EditorLine {
  if (type === "transfer") return { ...line, quantity: text };
  const base = line.available ?? line.baseStock;
  if (column === "newCount") {
    const count = readCell(text, true);
    const change =
      count.kind === "value" && base !== null
        ? Math.round((count.value - base) * 1000) / 1000
        : null;
    return {
      ...line,
      newCount: text,
      quantity: change === null ? "" : signedText(change),
      enteredAs: "newCount",
      baseStock: base,
    };
  }
  const change = readCell(text, true);
  const newCount =
    change.kind === "value" && base !== null ? quantityText(base + change.value) : "";
  return { ...line, quantity: text, newCount, enteredAs: "change", baseStock: base };
}

/** The refusals of finalizing that point at what the user can fix on this page. */
const FIXABLE = new Set(["incomplete", "noLines", "zeroQuantity", "articleDeleted"]);

function MovementEditor({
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
}: MovementEditorProps) {
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const session = useSession();
  const rootRef = useRef<HTMLDivElement>(null);
  /** The address the editor navigates to itself (the first save moves the route to the draft); the leave guard lets it pass. */
  const ownNavigation = useRef<string | null>(null);
  const [stamps, setStamps] = useState<{
    created: MovementStamp;
    lastChanged: MovementStamp;
  } | null>(movement ? { created: movement.created, lastChanged: movement.lastChanged } : null);

  const [initial] = useState(() => (movement ? toEditorState(movement) : emptyState(type)));
  const [state, setState] = useState<EditorState>(initial);
  const stateRef = useRef(initial);
  /** The last document handed to autosave, so changes that do not alter it (a decimal still waiting) cost no request. */
  const [initialJson] = useState(() => JSON.stringify(toDocument(initial, () => true)));
  const pushed = useRef(initialJson);
  const decimals = useDecimalConfirm();
  const [createdId, setCreatedId] = useState<string | null>(null);
  const [number, setNumber] = useState<number | null>(movement ? Number(movement.number) : null);
  const [showProblems, setShowProblems] = useState(false);
  const [problemFocus, setProblemFocus] = useState(0);
  const [focusRequest, setFocusRequest] = useState<{ lineId: string; nonce: number } | null>(null);
  const focusNonce = useRef(0);
  const [removal, setRemoval] = useState<{ locationId: string; count: number } | null>(null);
  const [finalizeOpen, setFinalizeOpen] = useState(false);
  const [discardOpen, setDiscardOpen] = useState(false);
  const [refusal, setRefusal] = useState<StockRefusal | null>(null);
  /** Field errors of the last refused save or finalize; any change of the document clears them. */
  const [serverProblems, setServerProblems] = useState<Problem[]>([]);

  const kind = movementKinds[state.type];
  const draftId = movement?.id ?? createdId;
  // A revert draft is titled after the movement it reverts (US7): its type is read once from that movement.
  const revertOf = movement?.reverts ?? null;
  const revertOfId = revertOf?.id ?? null;
  const [revertedType, setRevertedType] = useState<MovementType | null>(null);
  useEffect(() => {
    if (revertOfId === null) return;
    let cancelled = false;
    api.getJson<StockMovement>(`/api/stock-movements/${encodeURIComponent(revertOfId)}`).then(
      (original) => {
        if (!cancelled) setRevertedType(original.type);
      },
      () => {},
    );
    return () => {
      cancelled = true;
    };
  }, [api, revertOfId]);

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
    onSaved: ({ data }) => {
      if (data?.number !== undefined) setNumber(Number(data.number));
      if (data?.created && data.lastChanged) {
        setStamps({ created: data.created, lastChanged: data.lastChanged });
      }
      if (data) mergeAvailable(data);
    },
    onError: (error) => {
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
  const { isConfirmed, markConfirmed } = decimals;

  /** The stock the server reports for the lines (their `available`) goes into the lines; the text the user typed stays. */
  const mergeAvailable = (saved: StockMovement) => {
    const known = new Map(
      saved.lines.map(
        (line) => [line.id, line.available == null ? null : Number(line.available)] as const,
      ),
    );
    if (known.size === 0) return;
    const current = stateRef.current;
    const next = {
      ...current,
      lines: current.lines.map((line) =>
        known.has(line.id) ? { ...line, available: known.get(line.id) ?? null } : line,
      ),
    };
    stateRef.current = next;
    setState(next);
  };

  /** Changes the state and hands the new document to autosave (research R4). */
  const apply = useCallback(
    (update: (previous: EditorState) => EditorState) => {
      const next = update(stateRef.current);
      stateRef.current = next;
      setState(next);
      setServerProblems((previous) => (previous.length === 0 ? previous : []));
      const document = toDocument(next, isConfirmed);
      const json = JSON.stringify(document);
      if (json !== pushed.current) {
        pushed.current = json;
        change(document);
      }
    },
    [change, isConfirmed, pushed],
  );

  // Counts the server holds count as confirmed: a reload never asks again.
  useEffect(() => {
    for (const line of stateRef.current.lines) {
      for (const [locationId, text] of Object.entries(line.counts)) {
        const cell = readCell(text);
        if (cell.kind === "value") markConfirmed(cellKey(line.id, locationId), cell.value);
      }
    }
  }, [markConfirmed]);

  const names = useMemo(() => {
    const map = new Map<string, string>();
    for (const location of locations) map.set(location.id, location.name);
    for (const location of movement?.locations ?? []) map.set(location.id, location.name);
    return map;
  }, [locations, movement]);
  const locationName = useCallback((locationId: string) => names.get(locationId) ?? "", [names]);

  const typeName = t(`stock.type.${state.type}`);
  const title =
    revertOf !== null
      ? revertedType !== null
        ? t("stock.revert.title", {
            type: t(`stock.type.${revertedType}`),
            number: revertOf.number,
          })
        : t("stock.revert.titleShort", { number: revertOf.number })
      : number !== null
        ? t("stock.title.draft", { type: typeName, number })
        : kind
          ? t(kind.titleKey)
          : typeName;

  // The shell sets the title from the route; the movement's number comes later and wins (effects run after the shell's).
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
      apply((previous) => ({ ...previous, lines: [...previous.lines, line] }));
      focusLine(line.id);
    },
    [apply, focusLine, setMessage],
  );

  // Back from the article form: `?addArticle={id}` adds the new article and focuses its count (research R10).
  const addId = searchParams.get("addArticle");
  const handledAdd = useRef<string | null>(null);
  useEffect(() => {
    if (addId === null || handledAdd.current === addId) return;
    handledAdd.current = addId;
    api
      .getJson<{ id: string; articleNumber: number | string; name: string; isActive: boolean }>(
        `/api/articles/${encodeURIComponent(addId)}`,
      )
      .then(
        (article) => {
          addArticle({
            id: article.id,
            articleNumber: Number(article.articleNumber),
            name: article.name,
            isActive: article.isActive,
          });
          setMessage({ tone: "success", text: t("stock.articleCreated", { name: article.name }) });
        },
        () => setMessage({ tone: "error", text: t("common.saveFailed") }),
      );
    setSearchParams(
      (previous) => {
        const next = new URLSearchParams(previous);
        next.delete("addArticle");
        return next;
      },
      { replace: true },
    );
  }, [addId, api, addArticle, setMessage, setSearchParams]);

  // After "Abschließen" found problems: the first marked field gets the focus.
  useEffect(() => {
    if (problemFocus === 0) return;
    const root = rootRef.current;
    const marked = root?.querySelector<HTMLElement>('[aria-invalid="true"]');
    (marked ?? root?.querySelector<HTMLElement>('input[inputmode="search"]'))?.focus();
  }, [problemFocus]);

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
  const problems = [...(showProblems ? validate(state, isConfirmed) : []), ...serverProblems];

  const patchHeader = (patch: HeaderPatch) => apply((previous) => ({ ...previous, ...patch }));

  const removeLocation = (locationId: string) =>
    apply((previous) => ({
      ...previous,
      locationIds: previous.locationIds.filter((id) => id !== locationId),
      lines: previous.lines.map((line) => {
        const counts = { ...line.counts };
        delete counts[locationId];
        return { ...line, counts };
      }),
    }));

  const toggleLocation = (locationId: string, checked: boolean) => {
    if (checked) {
      // Columns follow the order of the location list.
      apply((previous) => {
        const chosen = new Set([...previous.locationIds, locationId]);
        const ordered = locations.filter((l) => chosen.has(l.id)).map((l) => l.id);
        const rest = previous.locationIds.filter((id) => !ordered.includes(id));
        return { ...previous, locationIds: [...ordered, ...rest] };
      });
      return;
    }
    const count = countsAt(stateRef.current, locationId);
    if (count > 0) setRemoval({ locationId, count });
    else removeLocation(locationId);
  };

  /** A field of a line changed: a delivery's count, or the transfer's count and the correction's two values (kept in step). */
  const changeCell = (lineId: string, column: string, text: string) => {
    if (stateRef.current.type === "delivery") {
      apply((previous) => ({
        ...previous,
        lines: previous.lines.map((line) =>
          line.id === lineId ? { ...line, counts: { ...line.counts, [column]: text } } : line,
        ),
      }));
      return;
    }
    apply((previous) => ({
      ...previous,
      lines: previous.lines.map((line) =>
        line.id === lineId ? typeField(stateRef.current.type, line, column, text) : line,
      ),
    }));
  };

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
        if (heldBack) apply((previous) => previous);
      },
      correct: () => {
        input.focus();
        input.select();
      },
    });
  };

  const removeLine = (lineId: string) =>
    apply((previous) => ({ ...previous, lines: previous.lines.filter((l) => l.id !== lineId) }));

  /** Sends the recalculated lines of a `stockChanged` refusal and finalizes again (the user confirmed the new change). */
  const recalculate = async () => {
    const current = refusal;
    setRefusal(null);
    if (current) {
      apply((previous) => ({
        ...previous,
        lines: previous.lines.map((line) => {
          const hit = current.lines.find((l) => l.lineId === line.id);
          if (!hit || hit.currentStock === undefined || line.article === null) return line;
          const stock = Number(hit.currentStock);
          return line.enteredAs === "newCount"
            ? typeField("correction", { ...line, available: stock }, "newCount", line.newCount)
            : typeField("correction", { ...line, available: stock }, "quantity", line.quantity);
        }),
      }));
    }
    await finalize();
  };

  const lookup = (input: string) => {
    const query = new URLSearchParams({ input, ...kind.lookupParams(stateRef.current) });
    return api.getJson<ArticleLookupResult>(`/api/articles/lookup?${query}`);
  };

  const createArticle = async (prefill: { ean?: string; name?: string }) => {
    // The draft must exist: the article form returns to it.
    const saved = await autosave.settle();
    const id = autosave.draft().id;
    if (!saved || id === null) {
      setMessage({ tone: "error", text: t("common.saveFailed") });
      return;
    }
    const query = new URLSearchParams({
      vendorId: stateRef.current.vendorId,
      ...(prefill.ean ? { ean: prefill.ean } : { name: prefill.name ?? "" }),
      returnTo: `${LIST}/${id}`,
    });
    ownNavigation.current = "/artikelverwaltung/artikel/neu";
    void navigate(`/artikelverwaltung/artikel/neu?${query}`);
  };

  const reasonName = reasons.find((reason) => reason.id === state.reasonId)?.name ?? "";

  const requestFinalize = () => {
    if (validate(stateRef.current, isConfirmed).length === 0) {
      setFinalizeOpen(true);
      return;
    }
    setShowProblems(true);
    setProblemFocus((n) => n + 1);
    setMessage({ tone: "error", text: t("stock.error.checkMarked") });
  };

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
        text: t("stock.finalized", {
          type: t(`stock.type.${data.type}`),
          number: Number(data.number),
        }),
      });
      onFinalized(data);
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
          setServerProblems(found);
          setMessage({ tone: "error", text: t("stock.error.checkMarked") });
          return false;
        }
      }
      if (error instanceof ConflictError && error.code && FIXABLE.has(error.code)) {
        setFinalizeOpen(false);
        setShowProblems(true);
        setProblemFocus((n) => n + 1);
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
    const text = t("stock.discarded", { type: typeName, number: number ?? "" });
    ownNavigation.current = LIST;
    void navigate(LIST, { state: { statusMessage: { tone: "success", text } } });
    return false;
  };

  const { Header } = kind;
  const status = autosave.status;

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
              articleNumber: Number(article.articleNumber),
              name: article.name,
              isActive: article.isActive,
            },
            article.stockAtLocation ?? null,
          )
        }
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
      />

      <div className={styles.actionBar}>
        <div role="status" className={styles.autosave} data-status={status}>
          {status === "saving" && t("stock.autosave.saving")}
          {status === "saved" && t("stock.autosave.saved")}
          {status === "error" && (
            <>
              <span>{t("stock.autosave.error")}</span>
              <button type="button" className={styles.retry} onClick={autosave.retry}>
                {t("stock.autosave.retry")}
              </button>
            </>
          )}
        </div>
        <div className={styles.actions}>
          {draftId !== null && (
            <button type="button" className={styles.discard} onClick={() => setDiscardOpen(true)}>
              {t("stock.action.discard")}
            </button>
          )}
          <button type="button" className={styles.finalize} onClick={requestFinalize}>
            {t("stock.action.finalize")}
          </button>
        </div>
      </div>

      {decimals.dialog}
      <ConfirmDialog
        open={blocker.state === "blocked"}
        title={t("stock.leave.title")}
        body={t("stock.leave.body")}
        confirmLabel={t("stock.leave.confirm")}
        cancelLabel={t("stock.leave.cancel")}
        tone="danger"
        onCancel={() => {
          if (blocker.state === "blocked") blocker.reset();
        }}
        onConfirm={async () => {
          if (blocker.state === "blocked") blocker.proceed();
          return false;
        }}
      />
      <ConfirmDialog
        open={removal !== null}
        title={t("stock.location.remove.title")}
        body={
          removal
            ? t(
                removal.count === 1
                  ? "stock.location.remove.body.one"
                  : "stock.location.remove.body.other",
                { count: removal.count, name: locationName(removal.locationId) },
              )
            : ""
        }
        confirmLabel={t("stock.location.remove.confirm")}
        tone="danger"
        onCancel={() => setRemoval(null)}
        onConfirm={async () => {
          if (removal) removeLocation(removal.locationId);
          setRemoval(null);
          return false;
        }}
      />
      <StockRefusalDialog
        refusal={refusal}
        articleName={(lineId) =>
          stateRef.current.lines.find((l) => l.id === lineId)?.articleName ?? ""
        }
        locationName={locationName}
        recalculated={(hit) => {
          const line = stateRef.current.lines.find((l) => l.id === hit.lineId);
          if (!line) return null;
          if (line.enteredAs === "newCount") {
            const count = readCell(line.newCount, true);
            return count.kind === "value" && hit.currentStock !== undefined
              ? Math.round((count.value - Number(hit.currentStock)) * 1000) / 1000
              : null;
          }
          return correctionChange(line);
        }}
        onCheck={() => setRefusal(null)}
        onRecalculate={recalculate}
      />
      <FinalizeDialog
        open={finalizeOpen}
        type={state.type}
        summary={kind.finalizeSummary(state, { locationName, reasonName } satisfies FinalizeNames)}
        onCancel={() => setFinalizeOpen(false)}
        onConfirm={finalize}
      />
      <ConfirmDialog
        open={discardOpen}
        title={t("stock.discard.title")}
        body={t(state.lines.length === 1 ? "stock.discard.body.one" : "stock.discard.body.other", {
          type: typeName,
          number: number ?? "",
          lines: state.lines.length,
        })}
        confirmLabel={t("stock.discard.confirm")}
        tone="danger"
        onCancel={() => setDiscardOpen(false)}
        onConfirm={discard}
      />
    </div>
  );
}
