import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { ListToolbar } from "../../../components/ListToolbar";
import {
  PauseCircleIcon,
  PercentIcon,
  RotateCcwIcon,
  SearchIcon,
  TrashIcon,
} from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { TaxRateFormDialog, type TaxRateInput } from "./TaxRateFormDialog";
import { closedTexts, confirmTexts, type TaxRateConfirmKind } from "./confirmTexts";
import { formatPercentage } from "./formatPercentage";
import { TaxRateList, type TaxRateListItem } from "./TaxRateList";
import { useTaxRates } from "./useTaxRates";
import { ViewState } from "../../../components/ViewState";

const searchable = (rate: TaxRateListItem) =>
  formatPercentage(rate.percentage)
    .replace(/\u00a0/g, " ")
    .toLocaleLowerCase("de");

export default function TaxRatesPage() {
  const { state, reload, create, setActive, remove } = useTaxRates();
  const [formOpen, setFormOpen] = useState(false);
  const [pending, setPending] = useState<{
    kind: TaxRateConfirmKind;
    rate: TaxRateListItem;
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
  const firstActions = useRef(new Map<string, HTMLButtonElement>());
  // Where focus goes once the list has refreshed after a row disappeared (null = add button).
  const focusTarget = useRef<{ id: string | null } | null>(null);

  // Runs after every render and consumes a pending focus request once the refreshed list is shown.
  useEffect(() => {
    const target = focusTarget.current;
    if (target === null || state.status !== "ready") {
      return;
    }
    focusTarget.current = null;
    const next = target.id === null ? undefined : firstActions.current.get(target.id);
    (next ?? addButton.current)?.focus();
  });

  const term = search
    .trim()
    .replace(/\u00a0/g, " ")
    .toLocaleLowerCase("de");
  const visible: TaxRateListItem[] =
    state.status === "ready"
      ? state.rates.filter(
          (r) => (showInactive || r.isActive) && (term === "" || searchable(r).includes(term)),
        )
      : [];

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const { kind, rate } = pending;
    const name = formatPercentage(rate.percentage);
    const index = visible.findIndex((r) => r.id === rate.id);
    const neighbour = visible[index + 1] ?? visible[index - 1];
    const result =
      kind === "delete"
        ? await remove(rate.id, rate.etag)
        : await setActive(rate.id, kind === "reactivate", rate.etag);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      success(
        t(
          `taxRates.${kind === "delete" ? "deleted" : kind === "reactivate" ? "reactivated" : "deactivated"}`,
          { name },
        ),
      );
      if (kind === "delete" || (kind === "deactivate" && !showInactive)) {
        focusTarget.current = { id: neighbour?.id ?? null };
      }
    } else if (result.kind === "inUse") {
      failure(
        result.count === 1
          ? t("taxRates.inUse.one")
          : t("taxRates.inUse.other", { count: result.count }),
      );
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("taxRates.conflict") });
    } else {
      failure(t("taxRates.gone"));
      focusTarget.current = { id: neighbour?.id ?? null };
    }
    setPending(null);
    return false;
  };

  const submit = async (input: TaxRateInput) => {
    const result = await create(input);
    if (result.kind === "saved") {
      success(t("taxRates.created", { name: formatPercentage(input.percentage) }));
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("taxRates.title")}</h1>
      <ListToolbar
        searchLabel={t("taxRates.search.label")}
        searchPlaceholder={t("taxRates.search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        addLabel={t("taxRates.add")}
        onAdd={() => setFormOpen(true)}
        addButtonRef={addButton}
      />
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? t("taxRates.resultCount.one")
            : t("taxRates.resultCount.other", { count: visible.length })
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
        (state.rates.length === 0 ? (
          <ViewState kind="empty" icon={PercentIcon} text={t("taxRates.empty")} />
        ) : visible.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={term !== "" ? t("taxRates.noResults") : t("taxRates.onlyInactive")}
          />
        ) : (
          <TaxRateList
            rates={visible}
            renderActions={(rate) => {
              const name = formatPercentage(rate.percentage);
              const register = (el: HTMLButtonElement | null) => {
                if (el) {
                  firstActions.current.set(rate.id, el);
                } else {
                  firstActions.current.delete(rate.id);
                }
              };
              return (
                <>
                  {rate.isActive ? (
                    <RowActionButton
                      tone="accent"
                      icon={<PauseCircleIcon />}
                      label={t("taxRates.action.deactivate.label", { name })}
                      buttonRef={register}
                      onClick={() => setPending({ kind: "deactivate", rate })}
                    />
                  ) : (
                    <RowActionButton
                      tone="success"
                      icon={<RotateCcwIcon />}
                      label={t("taxRates.action.reactivate.label", { name })}
                      buttonRef={register}
                      onClick={() => setPending({ kind: "reactivate", rate })}
                    />
                  )}
                  <RowActionButton
                    tone="danger"
                    icon={<TrashIcon />}
                    label={t("taxRates.action.delete.label", { name })}
                    onClick={() => setPending({ kind: "delete", rate })}
                  />
                </>
              );
            }}
          />
        ))}
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? confirmTexts(pending.kind, pending.rate.percentage, pending.rate.proceedsAccountCount)
          : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <TaxRateFormDialog open={formOpen} onClose={() => setFormOpen(false)} onSubmit={submit} />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
