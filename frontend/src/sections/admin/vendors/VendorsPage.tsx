import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { ListToolbar } from "../../../components/ListToolbar";
import {
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  SearchIcon,
  TrashIcon,
  TruckIcon,
} from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { VendorFormDialog, type VendorInput } from "./VendorFormDialog";
import { closedTexts, confirmTexts, type VendorConfirmKind } from "./confirmTexts";
import { VendorList, type VendorListItem } from "./VendorList";
import { useVendors, type UpdateResult } from "./useVendors";
import { ViewState } from "../../../components/ViewState";

export default function VendorsPage() {
  const { state, reload, create, get, update, setActive, remove } = useVendors();
  const [dialog, setDialog] = useState<{ open: boolean; edit?: string }>({ open: false });
  const [pending, setPending] = useState<{
    kind: VendorConfirmKind;
    vendor: VendorListItem;
  } | null>(null);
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
  const success = (text: string) => setMessage({ tone: "success", text });
  const failure = (text: string) => setMessage({ tone: "error", text });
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
    if (target === null || state.status !== "ready") {
      return;
    }
    focusTarget.current = null;
    const next = target.id === null ? undefined : editButtons.current.get(target.id);
    (next ?? addButton.current)?.focus();
  });

  // Name-only, case-insensitive "contains" filter combined with the show-deactivated switch.
  const term = search.trim().toLocaleLowerCase("de");
  const visible: VendorListItem[] =
    state.status === "ready"
      ? state.vendors.filter(
          (v) =>
            (showInactive || v.isActive) &&
            (term === "" || v.name.toLocaleLowerCase("de").includes(term)),
        )
      : [];

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const { kind, vendor } = pending;
    const index = visible.findIndex((v) => v.id === vendor.id);
    const neighbour = visible[index + 1] ?? visible[index - 1];
    if (kind === "delete") {
      const result = await remove(vendor.id, vendor.etag);
      if (result.kind === "failed") {
        return true;
      }
      if (result.kind === "saved") {
        success(t("vendors.deleted", { name: vendor.name }));
      } else if (result.kind === "conflict") {
        setMessage({ tone: "warning", text: t("vendors.conflict") });
      } else if (result.kind === "hasArticles") {
        failure(t("vendors.hasArticles", { name: vendor.name, count: result.count }));
      } else if (result.kind === "hasStockMovements") {
        failure(t("vendors.hasStockMovements", { name: vendor.name, count: result.count }));
      } else {
        failure(t("vendors.gone"));
      }
      if (
        result.kind !== "conflict" &&
        result.kind !== "hasArticles" &&
        result.kind !== "hasStockMovements"
      ) {
        focusTarget.current = { id: neighbour?.id ?? null };
      }
      setPending(null);
      return false;
    }
    const target = kind === "reactivate";
    const result = await setActive(vendor.id, target, vendor.etag);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      success(t(target ? "vendors.reactivated" : "vendors.deactivated", { name: vendor.name }));
      if (!target && !showInactive) {
        focusTarget.current = { id: neighbour?.id ?? null };
      }
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("vendors.conflict") });
    } else {
      failure(t("vendors.gone"));
    }
    setPending(null);
    return false;
  };

  const submit = async (input: VendorInput, etag?: string): Promise<UpdateResult> => {
    if (dialog.edit !== undefined && etag !== undefined) {
      const result = await update(dialog.edit, input, etag);
      if (result.kind === "saved") {
        success(t("vendors.saved", { name: input.name.trim() }));
      }
      return result;
    }
    const result = await create(input);
    if (result.kind === "saved") {
      success(t("vendors.created", { name: result.vendor?.name ?? input.name.trim() }));
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("vendors.title")}</h1>
      <ListToolbar
        searchLabel={t("vendors.search.label")}
        searchPlaceholder={t("vendors.search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        addLabel={t("vendors.add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={addButton}
      />
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? t("vendors.resultCount.one")
            : t("vendors.resultCount.other", { count: visible.length })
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
        (state.vendors.length === 0 ? (
          <ViewState kind="empty" icon={TruckIcon} text={t("vendors.empty")} />
        ) : visible.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={term !== "" ? t("vendors.noResults") : t("vendors.onlyInactive")}
          />
        ) : (
          <VendorList
            vendors={visible}
            renderActions={(vendor) => (
              <>
                <RowActionButton
                  tone="info"
                  icon={<PencilIcon />}
                  label={t("vendors.action.edit.label", { name: vendor.name })}
                  buttonRef={(el) => {
                    if (el) {
                      editButtons.current.set(vendor.id, el);
                    } else {
                      editButtons.current.delete(vendor.id);
                    }
                  }}
                  onClick={() => setDialog({ open: true, edit: vendor.id })}
                />
                {vendor.isActive ? (
                  <RowActionButton
                    tone="accent"
                    icon={<PauseCircleIcon />}
                    label={t("vendors.action.deactivate.label", { name: vendor.name })}
                    onClick={() => setPending({ kind: "deactivate", vendor })}
                  />
                ) : (
                  <RowActionButton
                    tone="success"
                    icon={<RotateCcwIcon />}
                    label={t("vendors.action.reactivate.label", { name: vendor.name })}
                    onClick={() => setPending({ kind: "reactivate", vendor })}
                  />
                )}
                <RowActionButton
                  tone="danger"
                  icon={<TrashIcon />}
                  label={t("vendors.action.delete.label", { name: vendor.name })}
                  onClick={() => setPending({ kind: "delete", vendor })}
                />
              </>
            )}
          />
        ))}
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? confirmTexts(pending.kind, pending.vendor.name) : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <VendorFormDialog
        open={dialog.open}
        mode={dialog.edit === undefined ? "add" : "edit"}
        vendorId={dialog.edit}
        onClose={() => setDialog((d) => ({ ...d, open: false }))}
        onSubmit={submit}
        loadVendor={get}
        onGone={() => {
          failure(t("vendors.gone"));
          void reload();
        }}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
