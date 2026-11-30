import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import { PrinterIcon } from "../../../components/Icons";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { ViewState } from "../../../components/ViewState";
import { usePrinters } from "../../printers/usePrinters";
import { PrinterFormDialog } from "./PrinterFormDialog";
import { PrinterList } from "./PrinterList";
import { usePrintersAdmin } from "./usePrintersAdmin";
import toolbarStyles from "./PrintersPage.module.css";

/** Printer list for admins (`/admin/drucker`): polls every 15 s while visible (research R8). */
export default function PrintersPage() {
  const { printers, loading, error, refresh } = usePrinters(15000);
  const { create } = usePrintersAdmin();
  const navigate = useNavigate();
  const location = useLocation();
  const [dialogOpen, setDialogOpen] = useState(false);
  // A message handed over by the details page (the printer is gone) is shown once.
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  useEffect(() => {
    if ((location.state as { statusMessage?: StatusMessage } | null)?.statusMessage) {
      navigate(location.pathname, { replace: true, state: null });
    }
  }, [location, navigate]);
  const headingId = useId();
  const addButton = useRef<HTMLButtonElement>(null);

  const openDialog = useCallback(() => setDialogOpen(true), []);

  const addButtonElement = (
    <button
      tabIndex={0}
      ref={addButton}
      type="button"
      className={toolbarStyles.add}
      onClick={openDialog}
    >
      {t("printers.create")}
    </button>
  );

  // With no printers the empty state carries the one "Drucker anlegen" button; the toolbar does not repeat it.
  const showEmpty = !loading && (!error || printers.length > 0) && printers.length === 0;

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("printers.title")}</h1>
      <div className={toolbarStyles.toolbar}>{showEmpty ? null : addButtonElement}</div>
      {loading && <ViewState kind="loading" />}
      {!loading && error && printers.length === 0 && (
        <ViewState kind="error" text={t("error.network.body")} onRetry={() => void refresh()} />
      )}
      {showEmpty && (
        <ViewState
          kind="empty"
          icon={PrinterIcon}
          text={t("printers.list.empty")}
          action={addButtonElement}
        />
      )}
      {printers.length > 0 && <PrinterList printers={printers} />}
      <PrinterFormDialog
        open={dialogOpen}
        mode="add"
        onCancel={() => setDialogOpen(false)}
        onSubmit={create}
        onDone={(result) => {
          setDialogOpen(false);
          if (result.kind === "saved") {
            navigate(`/admin/drucker/${result.details.id}`, {
              state: {
                statusMessage: {
                  tone: "success",
                  text: t("printers.created", { name: result.details.name }),
                },
              },
            });
          }
        }}
      />
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
