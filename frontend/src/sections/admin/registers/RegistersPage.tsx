import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import styles from "../../../components/ListPage.module.css";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { ListToolbar } from "../../../components/ListToolbar";
import {
  CashRegisterIcon,
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  SearchIcon,
  TrashIcon,
} from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import {
  closedRegisterTexts,
  refusalText,
  registerConfirmTexts,
  type RegisterConfirmKind,
} from "./confirmTexts";
import { RegisterFormDialog, type RegisterFormValues } from "./RegisterFormDialog";
import { RegisterList } from "./RegisterList";
import { useRegisters, type RegisterWriteResult } from "./useRegisters";
import type { RegisterDto } from "./types";
import { ViewState } from "../../../components/ViewState";

const searchable = (register: RegisterDto) => register.name.toLocaleLowerCase("de");

/**
 * The admin list of registers ("Kassen"): search, the deactivated ones on a switch, the add dialog and the
 * row actions (edit, deactivate or reactivate, delete), each confirmed as on the details page.
 */
export default function RegistersPage() {
  const {
    state,
    reload,
    save,
    setActive,
    remove,
    loadLocations,
    loadAccounts,
    loadCardTerminals,
    loadRegister,
  } = useRegisters();
  const [dialog, setDialog] = useState<{ open: boolean; editId?: string }>({ open: false });
  const [pending, setPending] = useState<{
    kind: RegisterConfirmKind;
    register: RegisterDto;
  } | null>(null);
  const [showInactive, setShowInactive] = useState(false);
  const [search, setSearch] = useState("");
  const headingId = useId();
  const addButton = useRef<HTMLButtonElement>(null);
  const editButtons = useRef(new Map<string, HTMLButtonElement>());
  // Where focus goes once the list has refreshed after a row disappeared (null = add button).
  const focusTarget = useRef<{ id: string | null } | null>(null);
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

  useEffect(() => {
    const target = focusTarget.current;
    if (target === null || state.status !== "ready") {
      return;
    }
    focusTarget.current = null;
    const next = target.id === null ? undefined : editButtons.current.get(target.id);
    (next ?? addButton.current)?.focus();
  });

  const term = search.trim().toLocaleLowerCase("de");
  const visible = useMemo(
    () =>
      state.status === "ready"
        ? state.registers.filter(
            (r) => (showInactive || r.isActive) && (term === "" || searchable(r).includes(term)),
          )
        : [],
    [state, showInactive, term],
  );

  const submit = useCallback(
    async (
      values: RegisterFormValues,
      id?: string,
      etag?: string,
    ): Promise<RegisterWriteResult> => {
      const result = await save(
        {
          name: values.name,
          locationId: values.locationId,
          accountId: values.accountId,
          cardTerminalId: values.cardTerminalId,
        },
        id,
        etag,
      );
      if (result.kind === "saved") {
        setMessage({
          tone: "success",
          text:
            id === undefined
              ? t("registers.created", { name: values.name })
              : t("registers.saved", { name: values.name }),
        });
      }
      return result;
    },
    [save],
  );

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) return false;
    const { kind, register } = pending;
    const index = visible.findIndex((r) => r.id === register.id);
    const neighbour = visible[index + 1] ?? visible[index - 1];
    const result: RegisterWriteResult =
      kind === "delete"
        ? await remove(register.id, register.etag)
        : await setActive(register.id, kind === "reactivate", register.etag);
    if (result.kind === "failed" || result.kind === "invalid") return true;
    setPending(null);
    if (result.kind === "saved") {
      if (kind === "delete") {
        setMessage({ tone: "success", text: t("registers.deleted", { name: register.name }) });
        focusTarget.current = { id: neighbour?.id ?? null };
      } else if (kind === "reactivate") {
        setMessage({ tone: "success", text: t("registers.reactivated", { name: register.name }) });
      } else {
        setMessage({ tone: "success", text: t("registers.deactivated", { name: register.name }) });
        if (!showInactive) focusTarget.current = { id: neighbour?.id ?? null };
      }
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("registers.form.conflict") });
    } else if (result.kind === "refused") {
      setMessage({ tone: "error", text: t(refusalText(result.code)) });
    } else {
      setMessage({ tone: "error", text: t("registers.gone") });
    }
    return false;
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("registers.title")}</h1>
      <ListToolbar
        searchLabel={t("registers.search.label")}
        searchPlaceholder={t("registers.search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        addLabel={t("registers.add")}
        onAdd={() => setDialog({ open: true })}
        addButtonRef={addButton}
      />
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? t("registers.resultCount.one")
            : t("registers.resultCount.other", { count: visible.length })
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
        (state.registers.length === 0 ? (
          <ViewState kind="empty" icon={CashRegisterIcon} text={t("registers.empty")} />
        ) : visible.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={term !== "" ? t("registers.noResults") : t("registers.onlyInactive")}
          />
        ) : (
          <RegisterList
            registers={visible}
            renderActions={(register) => (
              <>
                <RowActionButton
                  tone="info"
                  icon={<PencilIcon />}
                  label={t("registers.action.edit.label", { name: register.name })}
                  buttonRef={(el) => {
                    if (el) {
                      editButtons.current.set(register.id, el);
                    } else {
                      editButtons.current.delete(register.id);
                    }
                  }}
                  onClick={() => setDialog({ open: true, editId: register.id })}
                />
                {register.isActive ? (
                  <RowActionButton
                    tone="accent"
                    icon={<PauseCircleIcon />}
                    label={t("registers.action.deactivate.label", { name: register.name })}
                    onClick={() => setPending({ kind: "deactivate", register })}
                  />
                ) : (
                  <RowActionButton
                    tone="success"
                    icon={<RotateCcwIcon />}
                    label={t("registers.action.reactivate.label", { name: register.name })}
                    onClick={() => setPending({ kind: "reactivate", register })}
                  />
                )}
                <RowActionButton
                  tone="danger"
                  icon={<TrashIcon />}
                  label={t("registers.action.delete.label", { name: register.name })}
                  onClick={() => setPending({ kind: "delete", register })}
                />
              </>
            )}
          />
        ))}
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? registerConfirmTexts(pending.kind, pending.register.name)
          : closedRegisterTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <RegisterFormDialog
        open={dialog.open}
        mode={dialog.editId === undefined ? "add" : "edit"}
        registerId={dialog.editId}
        onClose={() => setDialog((d) => ({ ...d, open: false }))}
        onSubmit={submit}
        loadLocations={loadLocations}
        loadAccounts={loadAccounts}
        loadCardTerminals={loadCardTerminals}
        loadRegister={loadRegister}
        onGone={() => {
          setMessage({ tone: "error", text: t("registers.gone") });
          void reload();
        }}
      />
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
