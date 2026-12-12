import { useEffect, useId, useState, type ReactNode } from "react";
import { useNavigate } from "react-router";
import type { ResourceResult } from "../api/useResourceApi";
import {
  closedConfirmTexts,
  type ConfirmKind,
  type ConfirmOutcomeTexts,
  type SavedResult,
} from "./AdminListPage";
import { BackLink } from "./BackLink";
import { DetailsPlaceholder, detailsStyles } from "./DetailsParts";
import type { StatusMessage } from "./StatusBar";
import { useDetails, type DetailsState } from "./useDetails";

/**
 * State of a details page: the loaded item (`useDetails`), the status message, the confirmation of a row action and
 * the way back to the list. `load` must be stable; `nameOf` gives the document title once the item is loaded.
 */
export function useAdminDetails<T extends { etag: string }>(
  load: (id: string) => Promise<T>,
  id: string,
  listPath: string,
  nameOf: (details: T) => string,
  /** Document title while the item is not loaded (without it the title stays as it is). */
  fallbackTitle?: string,
) {
  const details = useDetails(load, id);
  const navigate = useNavigate();
  const headingId = useId();
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const [pending, setPending] = useState<ConfirmKind | null>(null);

  const name = details.state.status === "ready" ? nameOf(details.state.details) : null;
  useEffect(() => {
    if (name === null && fallbackTitle === undefined) return;
    document.title = `${name ?? fallbackTitle} – KILIAN`;
  }, [name, fallbackTitle]);

  /** Back to the list; the message is shown there once (see `useHandedOverMessage`). */
  const leave = (value: StatusMessage) => navigate(listPath, { state: { statusMessage: value } });

  return { ...details, headingId, message, setMessage, pending, setPending, leave };
}

/** What `useDetailsConfirm` needs from `useAdminDetails`. */
interface DetailsConfirmPage {
  pending: ConfirmKind | null;
  setPending: (kind: ConfirmKind | null) => void;
  setMessage: (message: StatusMessage) => void;
  leave: (message: StatusMessage) => void;
  refresh: () => void;
}

/**
 * The confirmation of a row action on a details page: the dialog props and, once confirmed, `write` and the outcome
 * (message, back to the list when deleted or gone, or the item is read again). `onConfirm` resolves `true` when the
 * dialog must stay open (the write failed). `item` is `null` until the item is loaded.
 */
export function useDetailsConfirm<T extends { name: string }>(
  page: DetailsConfirmPage,
  item: T | null,
  write: (kind: ConfirmKind) => Promise<ResourceResult>,
  texts: ConfirmOutcomeTexts<T>,
) {
  const confirm = async (): Promise<boolean> => {
    const kind = page.pending;
    if (item === null || kind === null) return false;
    const result = await write(kind);
    if (result.kind === "failed" || result.kind === "invalid") return true;
    page.setPending(null);
    if (result.kind === "refused") {
      page.setMessage({ tone: "error", text: texts.refused(result, item) });
    } else if (result.kind === "gone") {
      page.leave({ tone: "error", text: texts.gone });
    } else if (result.kind === "conflict") {
      page.setMessage({ tone: "warning", text: texts.conflict });
      page.refresh();
    } else if (kind === "delete") {
      page.leave({ tone: "success", text: texts.done(kind, item, result as SavedResult) });
    } else {
      page.setMessage({ tone: "success", text: texts.done(kind, item, result as SavedResult) });
      page.refresh();
    }
    return false;
  };
  return {
    open: page.pending !== null,
    ...(page.pending && item ? texts.confirm(page.pending, item.name, item) : closedConfirmTexts),
    onCancel: () => page.setPending(null),
    onConfirm: confirm,
  };
}

/**
 * The page frame: back link and heading with a message while loading, gone or failed, else the section with the
 * back link and `children(details)`.
 */
export function AdminDetailsPage<T>({
  state,
  listPath,
  title,
  goneText,
  onRetry,
  headingId,
  children,
}: {
  state: DetailsState<T>;
  listPath: string;
  /** Heading while the item is not shown. */
  title: string;
  goneText: string;
  onRetry: () => void;
  headingId: string;
  children: (details: T) => ReactNode;
}) {
  if (state.status !== "ready") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback={listPath}
        title={title}
        goneText={goneText}
        onRetry={onRetry}
      />
    );
  }
  return (
    <section className={detailsStyles.page} aria-labelledby={headingId}>
      <BackLink fallback={listPath} />
      {children(state.details)}
    </section>
  );
}
