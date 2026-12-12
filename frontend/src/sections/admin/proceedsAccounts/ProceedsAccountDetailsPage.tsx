import { useCallback, useEffect, useId, useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { useResourceApi } from "../../../api/useResourceApi";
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
import { RelatedLinks } from "../../../components/RelatedLinks";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { useDetails } from "../../../components/useDetails";
import { t } from "../../../i18n/de";
import { formatPercentage } from "../taxRates/formatPercentage";
import { formatAccountLabel, kindLabel } from "./accountNumber";
import { closedTexts, confirmTexts, type ProceedsAccountConfirmKind } from "./confirmTexts";
import {
  ProceedsAccountFormDialog,
  type EditableAccount,
  type ProceedsAccountFormValues,
  type ProceedsAccountSubmitResult,
} from "./ProceedsAccountFormDialog";
import { proceedsAccountHistoryFormat } from "./proceedsAccountHistory";
import type { AccountDetailsDto } from "./types";
import { Badge } from "../../../components/Badge";

type Dto = AccountDetailsDto;

const LIST = "/admin/konten";
/** The 409 refusals this page shows a text for. */
const REFUSALS = ["inUse", "reactivationBlocked"];
const noRates = async () => [];

/** Details of one account (`/admin/konten/:id`) with its categories and history. */
export default function ProceedsAccountDetailsPage() {
  const { id = "" } = useParams();
  const { get, history, update, setActive, remove } = useResourceApi(
    "/api/proceeds-accounts",
    REFUSALS,
  );
  const navigate = useNavigate();
  const load = useCallback((accountId: string) => get<Dto>(accountId), [get]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const [editing, setEditing] = useState(false);
  const [pending, setPending] = useState<ProceedsAccountConfirmKind | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const headingId = useId();

  const account = state.status === "ready" ? state.details : null;
  const name = account ? formatAccountLabel(Number(account.accountNumber), account.name) : null;
  useEffect(() => {
    document.title = `${name ?? t("proceedsAccounts.details.title")} – KILIAN`;
  }, [name]);

  const leave = (statusMessage: StatusMessage) => navigate(LIST, { state: { statusMessage } });
  const gone = () => leave({ tone: "error", text: t("proceedsAccounts.gone") });

  const loadAccount = useCallback(
    async (accountId: string): Promise<EditableAccount> => {
      const dto = await get<Dto>(accountId);
      return {
        accountNumber: Number(dto.accountNumber),
        name: dto.name,
        kind: dto.kind,
        taxRate: dto.taxRate
          ? { ...dto.taxRate, percentage: Number(dto.taxRate.percentage) }
          : null,
        etag: dto.etag,
      };
    },
    [get],
  );

  const submit = async (
    values: ProceedsAccountFormValues,
    etag?: string,
  ): Promise<ProceedsAccountSubmitResult> => {
    const result = await update(id, { name: values.name }, etag ?? "");
    if (result.kind === "saved") {
      setMessage({
        tone: "success",
        text: t("proceedsAccounts.saved", {
          name: formatAccountLabel(Number(account?.accountNumber ?? 0), values.name.trim()),
        }),
      });
      refresh();
      return { kind: "saved" };
    }
    if (result.kind === "invalid" || result.kind === "conflict" || result.kind === "gone") {
      return result;
    }
    return { kind: "failed" };
  };

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!account || !name || pending === null) return false;
    const kind = pending;
    const result =
      kind === "delete"
        ? await remove(id, account.etag)
        : await setActive(id, kind === "reactivate", account.etag);
    if (result.kind === "failed" || result.kind === "invalid") return true;
    if (result.kind === "refused" && result.code === "reactivationBlocked" && !result.blockedBy)
      return true;
    setPending(null);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("proceedsAccounts.conflict") });
      refresh();
    } else if (result.kind === "refused" && result.code === "inUse") {
      setMessage({
        tone: "error",
        text:
          result.count === 1
            ? t("proceedsAccounts.inUse.one")
            : t("proceedsAccounts.inUse.other", { count: result.count }),
      });
    } else if (
      result.kind === "refused" &&
      result.code === "reactivationBlocked" &&
      result.blockedBy
    ) {
      setMessage({
        tone: "error",
        text: (
          <>
            {t("proceedsAccounts.reactivationBlocked.before")}
            <Link to={`/admin/steuersaetze/${result.blockedBy.id}`}>{result.blockedBy.label}</Link>
            {t("proceedsAccounts.reactivationBlocked.after")}
          </>
        ),
      });
    } else if (kind === "delete") {
      leave({ tone: "success", text: t("proceedsAccounts.deleted", { name }) });
    } else {
      const key =
        kind === "reactivate" ? "proceedsAccounts.reactivated" : "proceedsAccounts.deactivated";
      setMessage({ tone: "success", text: t(key, { name }) });
      refresh();
    }
    return false;
  };

  if (state.status !== "ready" || !account || !name) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("proceedsAccounts.details.title")}
        goneText={t("proceedsAccounts.details.gone")}
        onRetry={retry}
      />
    );
  }

  const rate = account.taxRate;
  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <DetailsHeader headingId={headingId} title={name} isActive={account.isActive}>
        <RowActionButton
          tone="info"
          icon={<PencilIcon />}
          label={t("proceedsAccounts.action.edit.label", { name })}
          onClick={() => setEditing(true)}
        />
        {account.isActive ? (
          <RowActionButton
            tone="accent"
            icon={<PauseCircleIcon />}
            label={t("proceedsAccounts.action.deactivate.label", { name })}
            onClick={() => setPending("deactivate")}
          />
        ) : (
          <RowActionButton
            tone="success"
            icon={<RotateCcwIcon />}
            label={t("proceedsAccounts.action.reactivate.label", { name })}
            onClick={() => setPending("reactivate")}
          />
        )}
        <RowActionButton
          tone="danger"
          icon={<TrashIcon />}
          label={t("proceedsAccounts.action.delete.label", { name })}
          onClick={() => setPending("delete")}
        />
      </DetailsHeader>
      <StatusAndStamps
        isActive={account.isActive}
        extra={[
          [t("accounts.col.type"), kindLabel(account.kind)],
          [
            t("proceedsAccounts.column.taxRate"),
            rate ? (
              <>
                <Link to={`/admin/steuersaetze/${rate.id}`}>
                  {formatPercentage(Number(rate.percentage))}
                </Link>
                {!rate.isActive && (
                  <>
                    {" "}
                    <Badge>{t("common.status.inactive")}</Badge>
                  </>
                )}
              </>
            ) : (
              "–"
            ),
          ],
        ]}
        created={account.created}
        lastChanged={account.lastChanged}
      />
      <RelatedLinks
        heading={t("proceedsAccounts.related.heading")}
        items={account.categories.map((category) => ({
          id: category.id,
          to: `/admin/kategorien/${category.id}`,
          label: category.displayName,
          isActive: category.isActive,
        }))}
      />
      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...proceedsAccountHistoryFormat}
      />
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? confirmTexts(
              pending,
              Number(account.accountNumber),
              account.name,
              Number(account.categoryCount),
            )
          : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <ProceedsAccountFormDialog
        open={editing}
        mode="edit"
        accountId={id}
        onClose={() => setEditing(false)}
        onSubmit={submit}
        loadTaxRates={noRates}
        loadAccount={loadAccount}
        onGone={gone}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
