import {
  useCallback,
  useEffect,
  useId,
  useRef,
  useState,
  type ComponentType,
  type ReactNode,
} from "react";
import { useLocation, useNavigate } from "react-router";
import type { Refused, ResourceResult } from "../api/useResourceApi";
import { t } from "../i18n/de";
import type { AdminListState } from "../sections/admin/useAdminResource";
import type { ConfirmTone } from "./ConfirmDialog";
import { PauseCircleIcon, PencilIcon, RotateCcwIcon, SearchIcon, TrashIcon } from "./Icons";
import styles from "./ListPage.module.css";
import { RowActionButton } from "./RowActionButton";
import type { StatusMessage } from "./StatusBar";
import { ViewState } from "./ViewState";

/** Which confirmation a row action shows; decides texts and the confirm button tone. */
export type ConfirmKind = "delete" | "deactivate" | "reactivate";

/** Title, body, confirm label and tone of a confirmation dialog. */
export interface ConfirmTexts {
  title: string;
  body: string;
  confirmLabel: string;
  tone: ConfirmTone;
}

/** Placeholder props while the confirmation dialog is closed. */
export const closedConfirmTexts: ConfirmTexts = {
  title: "",
  body: "",
  confirmLabel: "",
  tone: "danger",
};

/** A write that went through (`data` is what the server answered, if anything). */
export type SavedResult = Extract<ResourceResult, { kind: "saved" }>;

/**
 * The texts shown after a confirmed action; `refused` is the text of a 409 the resource lists as a refusal (text or
 * text with a link). `confirm` also gets the item and `done` the saved result, for texts that depend on more than the name.
 */
export interface ConfirmOutcomeTexts<T> {
  confirm: (kind: ConfirmKind, name: string, item: T) => ConfirmTexts;
  done: (kind: ConfirmKind, item: T, result: SavedResult) => string;
  conflict: string;
  gone: string;
  refused: (result: Refused, item: T) => ReactNode;
}

/** The accessible names of the row actions (and the details page actions). */
export interface RowActionLabels {
  edit: string;
  deactivate: string;
  reactivate: string;
  delete: string;
}

/** Edit, deactivate or reactivate, and delete buttons of one item, as on the list rows and the details header. */
export function AdminRowActions({
  isActive,
  labels,
  onEdit,
  onAsk,
  editRef,
}: {
  isActive: boolean;
  labels: RowActionLabels;
  onEdit: () => void;
  onAsk: (kind: ConfirmKind) => void;
  editRef?: (element: HTMLButtonElement | null) => void;
}) {
  return (
    <>
      <RowActionButton
        tone="info"
        icon={<PencilIcon />}
        label={labels.edit}
        buttonRef={editRef}
        onClick={onEdit}
      />
      {isActive ? (
        <RowActionButton
          tone="accent"
          icon={<PauseCircleIcon />}
          label={labels.deactivate}
          onClick={() => onAsk("deactivate")}
        />
      ) : (
        <RowActionButton
          tone="success"
          icon={<RotateCcwIcon />}
          label={labels.reactivate}
          onClick={() => onAsk("reactivate")}
        />
      )}
      <RowActionButton
        tone="danger"
        icon={<TrashIcon />}
        label={labels.delete}
        onClick={() => onAsk("delete")}
      />
    </>
  );
}

/**
 * The status message and the confirmation of a row action, shared by the list and the details page: a message
 * handed over by another page (after deleting there) is shown once.
 */
export function useHandedOverMessage() {
  const location = useLocation();
  const navigate = useNavigate();
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  useEffect(() => {
    if ((location.state as { statusMessage?: StatusMessage } | null)?.statusMessage) {
      navigate(location.pathname, { replace: true, state: null });
    }
  }, [location, navigate]);
  const dismissMessage = useCallback(() => setMessage(null), []);
  return { message, setMessage, dismissMessage };
}

/**
 * State of a list page: heading id, status message, search term, "show deactivated" switch, the filtered rows and
 * the focus hand-over after a row disappeared. `matches` gets the rows' lower-cased, trimmed search term (de).
 */
export function useListPage<T extends { id: string; name?: string; isActive: boolean }>(
  items: readonly T[] | null,
  matches: (item: T, term: string) => boolean = (item, term) =>
    (item.name ?? "").toLocaleLowerCase("de").includes(term),
  normalise: (search: string) => string = (search) => search,
) {
  const { message, setMessage, dismissMessage } = useHandedOverMessage();
  const headingId = useId();
  const addButton = useRef<HTMLButtonElement>(null);
  const [showInactive, setShowInactive] = useState(false);
  const [search, setSearch] = useState("");
  const editButtons = useRef(new Map<string, HTMLButtonElement>());
  // Where focus goes once the list has refreshed after a row disappeared (null = add button).
  const focusTarget = useRef<{ id: string | null } | null>(null);

  // Runs after every render and consumes a pending focus request once the refreshed list is shown.
  useEffect(() => {
    const target = focusTarget.current;
    if (target === null || items === null) {
      return;
    }
    focusTarget.current = null;
    const next = target.id === null ? undefined : editButtons.current.get(target.id);
    (next ?? addButton.current)?.focus();
  });

  // Case-insensitive "contains" filter combined with the show-deactivated switch.
  const term = normalise(search.trim()).toLocaleLowerCase("de");
  const visible: T[] = (items ?? []).filter(
    (item) => (showInactive || item.isActive) && (term === "" || matches(item, term)),
  );

  /** Ref callback that registers the focus target of a row (its first action button). */
  const rowRef = (id: string) => (element: HTMLButtonElement | null) => {
    if (element) {
      editButtons.current.set(id, element);
    } else {
      editButtons.current.delete(id);
    }
  };

  /** After the refresh focus moves to the row below the removed one, else the one above, else the add button. */
  const focusNeighbourOf = (id: string) => {
    const index = visible.findIndex((item) => item.id === id);
    const neighbour = visible[index + 1] ?? visible[index - 1];
    focusTarget.current = { id: neighbour?.id ?? null };
  };

  return {
    headingId,
    message,
    setMessage,
    dismissMessage,
    success: (text: ReactNode) => setMessage({ tone: "success", text }),
    failure: (text: ReactNode) => setMessage({ tone: "error", text }),
    search,
    setSearch,
    showInactive,
    setShowInactive,
    term,
    visible,
    addButton,
    rowRef,
    focusNeighbourOf,
  };
}

/**
 * Confirmation of a row action (the dialog props, the write and the message that follows). Resolves `true` from
 * `confirm` when the dialog must stay open (the write failed). Focus moves on after a delete (unless refused or
 * conflicting) and after deactivating a row that disappears from the list.
 */
export function useRowConfirm<T extends { id: string; etag: string; name: string }>(
  page: {
    setMessage: (message: StatusMessage) => void;
    success: (text: ReactNode) => void;
    failure: (text: ReactNode) => void;
    showInactive: boolean;
    focusNeighbourOf: (id: string) => void;
  },
  write: (kind: ConfirmKind, item: T) => Promise<ResourceResult>,
  texts: ConfirmOutcomeTexts<T>,
  /** Whether focus moves on when the item is gone: after a delete only, after every action or never. */
  goneFocus: "delete" | "always" | "never" = "delete",
) {
  const [pending, setPending] = useState<{ kind: ConfirmKind; item: T } | null>(null);

  const confirm = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const { kind, item } = pending;
    const result = await write(kind, item);
    if (result.kind === "failed" || result.kind === "invalid") {
      return true;
    }
    if (result.kind === "saved") {
      page.success(texts.done(kind, item, result));
      if (kind === "delete" || (kind === "deactivate" && !page.showInactive)) {
        page.focusNeighbourOf(item.id);
      }
    } else if (result.kind === "conflict") {
      page.setMessage({ tone: "warning", text: texts.conflict });
    } else if (result.kind === "refused") {
      page.failure(texts.refused(result, item));
    } else {
      page.failure(texts.gone);
      if (goneFocus === "always" || (goneFocus === "delete" && kind === "delete")) {
        page.focusNeighbourOf(item.id);
      }
    }
    setPending(null);
    return false;
  };

  return {
    ask: (kind: ConfirmKind, item: T) => setPending({ kind, item }),
    dialogProps: {
      open: pending !== null,
      ...(pending
        ? texts.confirm(pending.kind, pending.item.name, pending.item)
        : closedConfirmTexts),
      onCancel: () => setPending(null),
      onConfirm: confirm,
    },
  };
}

/**
 * Below the toolbar: the polite result count while searching, then the loading, error, empty and no-match states,
 * or `children` (the table) when rows are shown.
 */
export function AdminListBody<T>({
  state,
  visibleCount,
  searching,
  onRetry,
  emptyIcon,
  texts,
  children,
}: {
  state: AdminListState<T>;
  visibleCount: number;
  /** A search term is entered. */
  searching: boolean;
  onRetry: () => void;
  emptyIcon: ComponentType<{ size?: number }>;
  texts: {
    resultCountOne: string;
    resultCountOther: (count: number) => string;
    empty: string;
    noResults: string;
    onlyInactive: string;
  };
  children: ReactNode;
}) {
  return (
    <>
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && searching && visibleCount > 0
          ? visibleCount === 1
            ? texts.resultCountOne
            : texts.resultCountOther(visibleCount)
          : ""}
      </div>
      {state.status === "loading" && <ViewState kind="loading" />}
      {state.status === "error" && (
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={onRetry}
        />
      )}
      {state.status === "ready" &&
        (state.items.length === 0 ? (
          <ViewState kind="empty" icon={emptyIcon} text={texts.empty} />
        ) : visibleCount === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={searching ? texts.noResults : texts.onlyInactive}
          />
        ) : (
          children
        ))}
    </>
  );
}
