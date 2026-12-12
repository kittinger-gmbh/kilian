import { useCallback, useEffect, useId, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import toolbarStyles from "../../../components/ListToolbar.module.css";
import { PercentIcon, PlusIcon } from "../../../components/Icons";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { ViewState } from "../../../components/ViewState";
import { useAdminResource } from "../useAdminResource";
import { DiscountLevelFormDialog } from "./DiscountLevelFormDialog";
import { DiscountLevelList } from "./DiscountLevelList";
import { discountLevelResource } from "./discountLevelResource";
import type { DiscountLevelInput, SubmitResult } from "./useDiscountLevels";

/** `/admin/rabattstufen`: every discount level by name, with its percentage, the default mark and the customer count. */
export default function DiscountLevelsPage() {
  const { state, reload, create } = useAdminResource(discountLevelResource);
  const [dialogOpen, setDialogOpen] = useState(false);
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
  const headingId = useId();

  const submit = async (input: DiscountLevelInput): Promise<SubmitResult> => {
    const result = await create(input);
    if (result.kind === "saved") {
      setMessage({ tone: "success", text: t("discountLevels.created", { name: input.name }) });
    }
    return result;
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("discountLevels.list.title")}</h1>
      <div className={toolbarStyles.listToolbar}>
        <button
          type="button"
          tabIndex={0}
          className={toolbarStyles.addButton}
          aria-label={t("discountLevels.add")}
          title={t("discountLevels.add")}
          onClick={() => setDialogOpen(true)}
        >
          <PlusIcon />
          <span className={toolbarStyles.addLabel}>{t("discountLevels.add")}</span>
        </button>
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
        (state.items.length === 0 ? (
          <ViewState kind="empty" icon={PercentIcon} text={t("discountLevels.empty")} />
        ) : (
          <DiscountLevelList levels={state.items} />
        ))}
      <DiscountLevelFormDialog
        open={dialogOpen}
        mode="add"
        onClose={() => setDialogOpen(false)}
        onSubmit={submit}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
