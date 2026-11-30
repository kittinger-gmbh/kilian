import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { ListToolbar } from "../../../components/ListToolbar";
import {
  BookmarkIcon,
  MapPinIcon,
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  SearchIcon,
  TrashIcon,
} from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { NamedItemFormDialog, type FormOutcome } from "./NamedItemFormDialog";
import { NamedItemList } from "./NamedItemList";
import {
  closedTexts,
  confirmTexts,
  refusalText,
  text,
  type CorrectionDirection,
  type NamedItemConfig,
  type NamedItemConfirmKind,
} from "./namedItemConfig";
import { useNamedItems, type NamedItem } from "./useNamedItems";
import { ViewState } from "../../../components/ViewState";

/** The list page of one name-only master-data kind (`/admin/lagerorte`, `/admin/bewegungsgruende`). */
export function NamedItemsPage({ config }: { config: NamedItemConfig }) {
  const { state, reload, refresh, create, resource } = useNamedItems(config);
  const [dialog, setDialog] = useState<{ open: boolean; editId?: string }>({ open: false });
  // Bumped after a 412: the dialog is remounted with the reloaded item and the conflict note.
  const [dialogVersion, setDialogVersion] = useState(0);
  const [conflict, setConflict] = useState(false);
  const [pending, setPending] = useState<{ kind: NamedItemConfirmKind; item: NamedItem } | null>(
    null,
  );
  // A message handed over by the details page (after deleting there) is shown once.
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
  const success = (value: string) => setMessage({ tone: "success", text: value });
  const failure = (value: string) => setMessage({ tone: "error", text: value });
  const headingId = useId();
  const addButton = useRef<HTMLButtonElement>(null);
  const [showInactive, setShowInactive] = useState(false);
  const [search, setSearch] = useState("");
  const editButtons = useRef(new Map<string, HTMLButtonElement>());
  // Where focus goes once the list has refreshed after a row disappeared (null = add button).
  const focusTarget = useRef<{ id: string | null } | null>(null);

  useEffect(() => {
    const target = focusTarget.current;
    if (target === null || state.status !== "ready") return;
    focusTarget.current = null;
    const next = target.id === null ? undefined : editButtons.current.get(target.id);
    (next ?? addButton.current)?.focus();
  });

  // Name-only, case-insensitive "contains" filter combined with the show-deactivated switch.
  const term = search.trim().toLocaleLowerCase("de");
  const all = state.status === "ready" ? state.items : [];
  const visible: NamedItem[] = all.filter(
    (item) =>
      (showInactive || item.isActive) &&
      (term === "" || item.name.toLocaleLowerCase("de").includes(term)),
  );
  const editItem =
    dialog.editId === undefined ? undefined : all.find((item) => item.id === dialog.editId);

  const closeDialog = () => {
    setDialog((d) => ({ ...d, open: false }));
    setConflict(false);
  };

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) return false;
    const { kind, item } = pending;
    const index = visible.findIndex((v) => v.id === item.id);
    const neighbour = visible[index + 1] ?? visible[index - 1];
    const result =
      kind === "delete"
        ? await resource.remove(item.id, item.etag)
        : await resource.setActive(item.id, kind === "reactivate", item.etag);
    if (result.kind === "failed") return true;
    setPending(null);
    if (result.kind === "saved") {
      success(
        text(
          config,
          `${kind === "delete" ? "deleted" : kind === "reactivate" ? "reactivated" : "deactivated"}`,
          { name: item.name },
        ),
      );
      if (kind === "delete" || (kind === "deactivate" && !showInactive)) {
        focusTarget.current = { id: neighbour?.id ?? null };
      }
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: text(config, "conflict") });
    } else if (result.kind === "gone") {
      failure(text(config, "gone"));
    } else if (
      result.kind === "inUse" ||
      result.kind === "hasStock" ||
      result.kind === "fixedReason" ||
      result.kind === "hasInventoryRuns" ||
      result.kind === "usedByRegisters"
    ) {
      const count = "count" in result ? result.count : undefined;
      const names = "names" in result ? result.names : undefined;
      failure(refusalText(config, result.kind, item.name, count, names) ?? t("common.saveFailed"));
    } else {
      failure(t("common.saveFailed"));
    }
    refresh();
    return false;
  };

  /** Save of the dialog: a new item, or a rename with the ETag of the item as it was listed. */
  const submit = async (
    name: string,
    current?: NamedItem,
    correctionDirection?: CorrectionDirection,
  ): Promise<FormOutcome> => {
    if (current) {
      const result = await resource.update(
        current.id,
        correctionDirection ? { name: name.trim(), correctionDirection } : { name: name.trim() },
        current.etag,
      );
      if (result.kind === "saved") {
        success(text(config, "saved", { name: name.trim() }));
        closeDialog();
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
        failure(text(config, "gone"));
        closeDialog();
        refresh();
        return { kind: "gone" };
      }
      return { kind: "failed" };
    }
    const result = await create(name, correctionDirection);
    if (result.kind === "saved") {
      success(text(config, "created", { name: result.item?.name ?? name.trim() }));
      closeDialog();
      return { kind: "saved" };
    }
    if (result.kind === "invalid" && result.errors.name?.includes("duplicate"))
      return { kind: "duplicate" };
    return { kind: "failed" };
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{text(config, "title")}</h1>
      <ListToolbar
        searchLabel={text(config, "search.label")}
        searchPlaceholder={text(config, "search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        addLabel={text(config, "add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={addButton}
      />
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? text(config, "resultCount.one")
            : text(config, "resultCount.other", { count: visible.length })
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
          onRetry={() => void reload()}
        />
      )}
      {state.status === "ready" &&
        (all.length === 0 ? (
          <ViewState
            kind="empty"
            icon={config.prefix === "stockLocations" ? MapPinIcon : BookmarkIcon}
            text={text(config, "empty")}
          />
        ) : visible.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={term !== "" ? text(config, "noResults") : text(config, "onlyInactive")}
          />
        ) : (
          <NamedItemList
            config={config}
            items={visible}
            renderActions={(item) => (
              <>
                <RowActionButton
                  tone="info"
                  icon={<PencilIcon />}
                  label={text(config, "action.edit.label", { name: item.name })}
                  buttonRef={(el) => {
                    if (el) editButtons.current.set(item.id, el);
                    else editButtons.current.delete(item.id);
                  }}
                  onClick={() => setDialog({ open: true, editId: item.id })}
                />
                {item.isActive ? (
                  <RowActionButton
                    tone="accent"
                    icon={<PauseCircleIcon />}
                    label={text(config, "action.deactivate.label", { name: item.name })}
                    onClick={() => setPending({ kind: "deactivate", item })}
                  />
                ) : (
                  <RowActionButton
                    tone="success"
                    icon={<RotateCcwIcon />}
                    label={text(config, "action.reactivate.label", { name: item.name })}
                    onClick={() => setPending({ kind: "reactivate", item })}
                  />
                )}
                <RowActionButton
                  tone="danger"
                  icon={<TrashIcon />}
                  label={text(config, "action.delete.label", { name: item.name })}
                  onClick={() => setPending({ kind: "delete", item })}
                />
              </>
            )}
          />
        ))}
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? confirmTexts(config, pending.kind, pending.item.name) : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <NamedItemFormDialog
        key={dialogVersion}
        open={dialog.open}
        config={config}
        item={editItem}
        conflict={conflict}
        onClose={closeDialog}
        onSubmit={submit}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
