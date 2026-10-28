import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import { t } from "../../../i18n/de";
import styles from "./VendorsPage.module.css";
import { DeleteVendorDialog, type VendorConfirmKind } from "./DeleteVendorDialog";
import { VendorFormDialog, type VendorInput } from "./VendorFormDialog";
import { PauseCircleIcon, PencilIcon, PlusIcon, RotateCcwIcon, TrashIcon } from "./Icons";
import { RowActionButton } from "./RowActionButton";
import { StatusBar, type StatusMessage } from "./StatusBar";
import { VendorList, type VendorListItem } from "./VendorList";
import { useVendors, type UpdateResult } from "./useVendors";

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
  const searchId = useId();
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
      } else {
        failure(t("vendors.gone"));
      }
      if (result.kind !== "conflict") {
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
      <div className={styles.listToolbar}>
        <div className={styles.search}>
          <label htmlFor={searchId} className={styles.visuallyHidden}>
            {t("vendors.search.label")}
          </label>
          <input
            id={searchId}
            type="search"
            value={search}
            placeholder={t("vendors.search.placeholder")}
            autoComplete="off"
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>
        <label className={styles.switch}>
          <input
            type="checkbox"
            role="switch"
            checked={showInactive}
            onChange={(e) => setShowInactive(e.target.checked)}
          />
          <span>{t("vendors.showInactive")}</span>
        </label>
        <button
          ref={addButton}
          type="button"
          className={styles.addButton}
          aria-label={t("vendors.add")}
          title={t("vendors.add")}
          onClick={() => setDialog({ open: true })}
        >
          <PlusIcon />
        </button>
      </div>
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? t("vendors.resultCount.one")
            : t("vendors.resultCount.other", { count: visible.length })
          : ""}
      </div>
      {state.status === "loading" && <p>{t("loading")}</p>}
      {state.status === "error" && (
        <div className={styles.error}>
          <p>
            {state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })}
          </p>
          <button type="button" onClick={() => void reload()}>
            {t("error.retry")}
          </button>
        </div>
      )}
      {state.status === "ready" &&
        (state.vendors.length === 0 ? (
          <p>{t("vendors.empty")}</p>
        ) : visible.length === 0 ? (
          <p>{term !== "" ? t("vendors.noResults") : t("vendors.onlyInactive")}</p>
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
      <DeleteVendorDialog
        vendor={pending?.vendor ?? null}
        kind={pending?.kind}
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
