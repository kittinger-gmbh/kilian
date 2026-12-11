import { useCallback, useEffect, useId, useState } from "react";
import { useNavigate, useParams } from "react-router";
import buttonStyles from "../../../components/Button.module.css";
import { Badge } from "../../../components/Badge";
import { BackLink } from "../../../components/BackLink";
import { ConfirmDialog, type ConfirmTone } from "../../../components/ConfirmDialog";
import {
  DetailsPlaceholder,
  Fields,
  detailsStyles as styles,
} from "../../../components/DetailsParts";
import { HistorySection, type Stamp } from "../../../components/HistoryList";
import { PencilIcon, TrashIcon } from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { formatDate, formatTime } from "../../../components/formatStamp";
import { useDetails } from "../../../components/useDetails";
import { t, type MessageKey } from "../../../i18n/de";
import { DiscountLevelFormDialog } from "./DiscountLevelFormDialog";
import { discountLevelHistoryFormat } from "./discountLevelHistory";
import { formatPercent } from "./discountLevelFormat";
import {
  useDiscountLevelApi,
  type DiscountLevelInput,
  type SubmitResult,
} from "./useDiscountLevels";

type PendingKind = "delete" | "setDefault" | "removeDefault";

const LIST = "/admin/rabattstufen";

interface ConfirmKeys {
  title: MessageKey;
  body: MessageKey;
  confirm: MessageKey;
  tone: ConfirmTone;
}

const confirmKeys: Record<PendingKind, ConfirmKeys> = {
  delete: {
    title: "discountLevels.delete.title",
    body: "discountLevels.delete.body",
    confirm: "discountLevels.delete.confirm",
    tone: "danger",
  },
  setDefault: {
    title: "discountLevels.setDefault.title",
    body: "discountLevels.setDefault.body",
    confirm: "discountLevels.setDefault.confirm",
    tone: "accent",
  },
  removeDefault: {
    title: "discountLevels.removeDefault.title",
    body: "discountLevels.removeDefault.body",
    confirm: "discountLevels.removeDefault.confirm",
    tone: "accent",
  },
};

function stampText(stamp: Stamp): string {
  const params = { date: formatDate(stamp.at), time: formatTime(stamp.at) };
  return stamp.by
    ? t("common.details.stamp", { ...params, name: stamp.by })
    : t("common.history.entry.when", params);
}

/** Details of one discount level (`/admin/rabattstufen/:id`): percentage, customers, default mark, history. */
export default function DiscountLevelDetailsPage() {
  const { id = "" } = useParams();
  const { get, update, setDefault, remove, getHistory } = useDiscountLevelApi();
  const navigate = useNavigate();
  const load = useCallback((levelId: string) => get(levelId), [get]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const [editing, setEditing] = useState(false);
  const [pending, setPending] = useState<PendingKind | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const headingId = useId();

  const details = state.status === "ready" ? state.details : null;
  const name = details?.level.name ?? null;
  useEffect(() => {
    document.title = `${name ?? t("discountLevels.details.title")} – KILIAN`;
  }, [name]);

  /** Back to the list; the message is shown there once (see DiscountLevelsPage). */
  const leave = (statusMessage: StatusMessage) => navigate(LIST, { state: { statusMessage } });
  const gone = () => leave({ tone: "error", text: t("discountLevels.gone") });

  const submit = async (input: DiscountLevelInput, etag?: string): Promise<SubmitResult> => {
    const result = await update(id, input, etag ?? "");
    if (result.kind === "saved") {
      setMessage({ tone: "success", text: t("discountLevels.saved", { name: input.name }) });
      refresh();
    } else if (result.kind === "conflict") {
      refresh();
    }
    return result;
  };

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!details || pending === null) return false;
    const { level, etag } = details;
    if (pending === "delete") {
      const result = await remove(id, etag);
      if (result.kind === "failed") return true;
      setPending(null);
      if (result.kind === "saved") {
        leave({ tone: "success", text: t("discountLevels.deleted", { name: level.name }) });
      } else if (result.kind === "inUse") {
        setMessage({
          tone: "error",
          text: t("discountLevels.inUse", { count: result.count }),
        });
      } else if (result.kind === "conflict") {
        setMessage({ tone: "warning", text: t("discountLevels.conflict") });
        refresh();
      } else {
        gone();
      }
      return false;
    }
    const isDefault = pending === "setDefault";
    const result = await setDefault(id, isDefault, etag);
    if (result.kind === "failed") return true;
    setPending(null);
    if (result.kind === "saved") {
      setMessage({
        tone: "success",
        text: t(isDefault ? "discountLevels.defaultSet" : "discountLevels.defaultRemoved", {
          name: level.name,
        }),
      });
      refresh();
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("discountLevels.conflict") });
      refresh();
    } else {
      gone();
    }
    return false;
  };

  if (!details || name === null) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("discountLevels.details.title")}
        goneText={t("discountLevels.details.gone")}
        onRetry={retry}
      />
    );
  }

  const { level, created, changed } = details;
  const confirm = pending ? confirmKeys[pending] : null;

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <div className={styles.titleRow}>
        <h1 id={headingId} className={styles.title}>
          <span>{level.name}</span>{" "}
          {level.isDefault && <Badge>{t("discountLevels.badge.default")}</Badge>}
        </h1>
        <div className={styles.actions}>
          <RowActionButton
            tone="info"
            icon={<PencilIcon />}
            label={t("discountLevels.action.edit.label", { name: level.name })}
            onClick={() => setEditing(true)}
          />
          {level.isDefault ? (
            <button
              type="button"
              tabIndex={0}
              className={buttonStyles.secondary}
              onClick={() => setPending("removeDefault")}
            >
              {t("discountLevels.action.removeDefault")}
            </button>
          ) : (
            <button
              type="button"
              tabIndex={0}
              className={buttonStyles.secondary}
              onClick={() => setPending("setDefault")}
            >
              {t("discountLevels.action.setDefault")}
            </button>
          )}
          <RowActionButton
            tone="danger"
            icon={<TrashIcon />}
            label={t("discountLevels.action.delete.label", { name: level.name })}
            onClick={() => setPending("delete")}
          />
        </div>
      </div>
      <Fields
        items={[
          [t("discountLevels.details.percent"), formatPercent(level.percent)],
          [t("discountLevels.details.customers"), level.customerCount.toLocaleString("de-DE")],
        ]}
      />
      <div className={styles.stamps} role="group" aria-label={t("common.details.stamps")}>
        <Fields
          items={[
            [t("common.details.created"), stampText(created)],
            [t("common.details.lastChanged"), stampText(changed)],
          ]}
        />
      </div>
      <HistorySection
        loadHistory={() => getHistory(id)}
        refreshKey={`${id}:${version}`}
        {...discountLevelHistoryFormat}
      />
      <ConfirmDialog
        open={pending !== null}
        title={confirm ? t(confirm.title) : ""}
        body={confirm ? t(confirm.body, { name: level.name }) : ""}
        confirmLabel={confirm ? t(confirm.confirm) : ""}
        tone={confirm?.tone ?? "danger"}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <DiscountLevelFormDialog
        open={editing}
        mode="edit"
        levelId={id}
        onClose={() => setEditing(false)}
        onSubmit={submit}
        loadLevel={get}
        onGone={gone}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
