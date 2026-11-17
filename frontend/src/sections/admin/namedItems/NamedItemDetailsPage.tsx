import { useCallback, useEffect, useId, useState } from "react";
import { useNavigate, useParams } from "react-router";
import { BackLink } from "../../../components/BackLink";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import {
  DetailsHeader,
  DetailsPlaceholder,
  StatusAndStamps,
  detailsStyles as styles,
} from "../../../components/DetailsParts";
import { HistorySection, type Stamp } from "../../../components/HistoryList";
import { PauseCircleIcon, PencilIcon, RotateCcwIcon, TrashIcon } from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { useDetails } from "../../../components/useDetails";
import { t } from "../../../i18n/de";
import { NamedItemFormDialog, type FormOutcome } from "./NamedItemFormDialog";
import {
  closedTexts,
  confirmTexts,
  directionText,
  fixedNote,
  historyFormat,
  refusalText,
  text,
  type CorrectionDirection,
  type NamedItemConfig,
  type NamedItemConfirmKind,
} from "./namedItemConfig";
import { useResourceApi } from "../../../api/useResourceApi";
import type { NamedItem } from "./useNamedItems";
import notes from "./NamedItems.module.css";
import { Badge } from "../../../components/Badge";

/** A single item as the details endpoint returns it. */
export interface NamedItemDetails extends NamedItem {
  created: Stamp;
  lastChanged: Stamp;
}

/** Details of one item (`/admin/lagerorte/:id`, `/admin/bewegungsgruende/:id`) with the full history below. */
export function NamedItemDetailsPage({ config }: { config: NamedItemConfig }) {
  const { id = "" } = useParams();
  const resource = useResourceApi(config.base);
  const { get, history } = resource;
  const navigate = useNavigate();
  const load = useCallback((itemId: string) => get<NamedItemDetails>(itemId), [get]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const [editing, setEditing] = useState(false);
  const [conflict, setConflict] = useState(false);
  const [dialogVersion, setDialogVersion] = useState(0);
  const [pending, setPending] = useState<NamedItemConfirmKind | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const headingId = useId();

  const name = state.status === "ready" ? state.details.name : null;
  useEffect(() => {
    if (name === null) return;
    document.title = `${name} – KILIAN`;
  }, [name]);

  /** Back to the list; the message is shown there once. */
  const leave = (value: StatusMessage) =>
    navigate(config.listPath, { state: { statusMessage: value } });

  const back = <BackLink fallback={config.listPath} />;
  const title = text(config, "details.title");

  if (state.status === "loading") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback={config.listPath}
        title={title}
        goneText={text(config, "details.gone")}
        onRetry={retry}
      />
    );
  }
  if (state.status === "gone" || state.status === "error") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback={config.listPath}
        title={title}
        goneText={text(config, "details.gone")}
        onRetry={retry}
      />
    );
  }

  const item = state.details;
  const fixed = config.fixed && item.fixedKind != null;

  const submit = async (
    value: string,
    _item?: NamedItem,
    correctionDirection?: CorrectionDirection,
  ): Promise<FormOutcome> => {
    const result = await resource.update(
      id,
      correctionDirection ? { name: value.trim(), correctionDirection } : { name: value.trim() },
      item.etag,
    );
    if (result.kind === "saved") {
      setMessage({ tone: "success", text: text(config, "saved", { name: value.trim() }) });
      setEditing(false);
      setConflict(false);
      refresh();
      return { kind: "saved" };
    }
    if (result.kind === "invalid" && result.errors.name?.includes("duplicate"))
      return { kind: "duplicate" };
    if (result.kind === "conflict") {
      setConflict(true);
      setDialogVersion((v) => v + 1);
      refresh();
      return { kind: "conflict" };
    }
    if (result.kind === "gone") {
      leave({ tone: "error", text: text(config, "gone") });
      return { kind: "gone" };
    }
    return { kind: "failed" };
  };

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (pending === null) return false;
    const result =
      pending === "delete"
        ? await resource.remove(id, item.etag)
        : await resource.setActive(id, pending === "reactivate", item.etag);
    if (result.kind === "failed") return true;
    const kind = pending;
    setPending(null);
    if (result.kind === "saved" && kind === "delete") {
      leave({ tone: "success", text: text(config, "deleted", { name: item.name }) });
    } else if (result.kind === "saved") {
      const key = kind === "reactivate" ? "reactivated" : "deactivated";
      setMessage({ tone: "success", text: text(config, key, { name: item.name }) });
      refresh();
    } else if (result.kind === "gone") {
      leave({ tone: "error", text: text(config, "gone") });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: text(config, "conflict") });
      refresh();
    } else if (
      result.kind === "inUse" ||
      result.kind === "hasStock" ||
      result.kind === "fixedReason" ||
      result.kind === "hasInventoryRuns" ||
      result.kind === "usedByRegisters"
    ) {
      const count = "count" in result ? result.count : undefined;
      const names = "names" in result ? result.names : undefined;
      setMessage({
        tone: "error",
        text: refusalText(config, result.kind, item.name, count, names) ?? t("common.saveFailed"),
      });
    } else {
      setMessage({ tone: "error", text: t("common.saveFailed") });
    }
    return false;
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      {back}
      <DetailsHeader headingId={headingId} title={item.name} isActive={item.isActive}>
        {fixed ? (
          <Badge>{text(config, "fixed.badge")}</Badge>
        ) : (
          <>
            <RowActionButton
              tone="info"
              icon={<PencilIcon />}
              label={text(config, "action.edit.label", { name: item.name })}
              onClick={() => setEditing(true)}
            />
            {item.isActive ? (
              <RowActionButton
                tone="accent"
                icon={<PauseCircleIcon />}
                label={text(config, "action.deactivate.label", { name: item.name })}
                onClick={() => setPending("deactivate")}
              />
            ) : (
              <RowActionButton
                tone="success"
                icon={<RotateCcwIcon />}
                label={text(config, "action.reactivate.label", { name: item.name })}
                onClick={() => setPending("reactivate")}
              />
            )}
            <RowActionButton
              tone="danger"
              icon={<TrashIcon />}
              label={text(config, "action.delete.label", { name: item.name })}
              onClick={() => setPending("delete")}
            />
          </>
        )}
      </DetailsHeader>
      {fixed && <p className={notes.note}>{fixedNote()}</p>}
      <StatusAndStamps
        isActive={item.isActive}
        extra={
          config.correctionDirection
            ? [
                [
                  text(config, "column.correctionDirection"),
                  fixed ? "—" : directionText(item.correctionDirection ?? "both"),
                ],
              ]
            : []
        }
        created={item.created}
        lastChanged={item.lastChanged}
      />
      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...historyFormat(config)}
      />
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? confirmTexts(config, pending, item.name) : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <NamedItemFormDialog
        key={dialogVersion}
        open={editing}
        config={config}
        item={item}
        conflict={conflict}
        onClose={() => {
          setEditing(false);
          setConflict(false);
        }}
        onSubmit={submit}
      />
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
