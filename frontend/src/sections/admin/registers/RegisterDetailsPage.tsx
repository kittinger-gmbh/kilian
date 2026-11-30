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
import { HistorySection } from "../../../components/HistoryList";
import { PauseCircleIcon, PencilIcon, RotateCcwIcon, TrashIcon } from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { useDetails } from "../../../components/useDetails";
import { t } from "../../../i18n/de";
import { formatEuro } from "../../articles/formatEuro";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { cardTerminalStatusText } from "../cardTerminals/cardTerminalStatus";
import {
  registerConfirmTexts,
  closedRegisterTexts,
  refusalText,
  type RegisterConfirmKind,
} from "./confirmTexts";
import { RegisterFormDialog, type RegisterFormValues } from "./RegisterFormDialog";
import { registerHistoryFormat } from "./registerHistory";
import { useRegisters, type RegisterWriteResult } from "./useRegisters";
import type { RegisterDetailsDto } from "./types";
import { formatDayIso } from "./formatDay";

const LIST = "/admin/kassen";

/** Details of one register (`/admin/kassen/:id`): figures, stamps, actions and the expanded history. */
export default function RegisterDetailsPage() {
  const { id = "" } = useParams();
  const {
    get,
    history,
    save,
    setActive,
    remove,
    loadLocations,
    loadAccounts,
    loadCardTerminals,
    loadRegister,
  } = useRegisters();
  const navigate = useNavigate();
  const load = useCallback(async (registerId: string) => get(registerId), [get]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const [editing, setEditing] = useState(false);
  const [pending, setPending] = useState<RegisterConfirmKind | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const headingId = useId();

  const register = state.status === "ready" ? state.details : null;
  const name = register?.name ?? null;
  useEffect(() => {
    document.title = `${name ?? t("registers.details.title")} – KILIAN`;
  }, [name]);

  const leave = (statusMessage: StatusMessage) => navigate(LIST, { state: { statusMessage } });
  const gone = () => leave({ tone: "error", text: t("registers.gone") });

  const submit = async (values: RegisterFormValues, registerId?: string, etag?: string) => {
    const result = await save(values, registerId ?? id, etag);
    if (result.kind === "saved") {
      setMessage({ tone: "success", text: t("registers.saved", { name: values.name }) });
      refresh();
    }
    return result;
  };

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!register || pending === null) return false;
    const kind = pending;
    const result: RegisterWriteResult =
      kind === "delete"
        ? await remove(id, register.etag)
        : await setActive(id, kind === "reactivate", register.etag);
    if (result.kind === "failed" || result.kind === "invalid") return true;
    setPending(null);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("registers.form.conflict") });
      refresh();
    } else if (result.kind === "refused") {
      setMessage({ tone: "error", text: t(refusalText(result.code)) });
    } else if (kind === "delete") {
      leave({ tone: "success", text: t("registers.deleted", { name: register.name }) });
    } else {
      const key = kind === "reactivate" ? "registers.reactivated" : "registers.deactivated";
      setMessage({ tone: "success", text: t(key, { name: register.name }) });
      refresh();
    }
    return false;
  };

  if (state.status !== "ready" || !register) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("registers.details.title")}
        goneText={t("registers.details.gone")}
        onRetry={retry}
      />
    );
  }

  const details: RegisterDetailsDto = register;
  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <DetailsHeader headingId={headingId} title={details.name} isActive={details.isActive}>
        <RowActionButton
          tone="info"
          icon={<PencilIcon />}
          label={t("registers.action.edit.label", { name: details.name })}
          onClick={() => setEditing(true)}
        />
        {details.isActive ? (
          <RowActionButton
            tone="accent"
            icon={<PauseCircleIcon />}
            label={t("registers.action.deactivate.label", { name: details.name })}
            onClick={() => setPending("deactivate")}
          />
        ) : (
          <RowActionButton
            tone="success"
            icon={<RotateCcwIcon />}
            label={t("registers.action.reactivate.label", { name: details.name })}
            onClick={() => setPending("reactivate")}
          />
        )}
        <RowActionButton
          tone="danger"
          icon={<TrashIcon />}
          label={t("registers.action.delete.label", { name: details.name })}
          onClick={() => setPending("delete")}
        />
      </DetailsHeader>
      <StatusAndStamps
        isActive={details.isActive}
        extra={[
          [t("registers.fact.location"), details.location.name],
          [
            t("registers.fact.account"),
            formatAccountLabel(Number(details.account.accountNumber), details.account.name),
          ],
          [t("registers.fact.balance"), formatEuro(Number(details.balance))],
          [
            t("registers.fact.cardTerminal"),
            details.cardTerminal
              ? t("cardTerminals.option", {
                  name: details.cardTerminal.name,
                  status: cardTerminalStatusText(details.cardTerminal.status),
                })
              : t("registers.form.noCardTerminal"),
          ],
          [
            t("registers.fact.day"),
            details.dayStatus === "open" && details.openDayDate
              ? t("registers.dayStatus.open", { date: formatDayIso(details.openDayDate) })
              : t("registers.dayStatus.none"),
          ],
        ]}
        created={details.created}
        lastChanged={details.lastChanged}
      />
      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...registerHistoryFormat}
      />
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? registerConfirmTexts(pending, details.name) : closedRegisterTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <RegisterFormDialog
        open={editing}
        mode="edit"
        registerId={id}
        onClose={() => setEditing(false)}
        onSubmit={submit}
        loadLocations={loadLocations}
        loadAccounts={loadAccounts}
        loadCardTerminals={loadCardTerminals}
        loadRegister={loadRegister}
        onGone={gone}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
