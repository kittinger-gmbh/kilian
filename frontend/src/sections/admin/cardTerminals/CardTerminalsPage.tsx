import { useEffect, useId, useMemo, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router";
import styles from "../../../components/ListPage.module.css";
import { CreditCardIcon, SearchIcon } from "../../../components/Icons";
import { ListToolbar } from "../../../components/ListToolbar";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { ViewState } from "../../../components/ViewState";
import { t } from "../../../i18n/de";
import { AddCardTerminalDialog } from "./AddCardTerminalDialog";
import { CardTerminalList } from "./CardTerminalList";
import {
  useCardTerminalList,
  useCardTerminalsAdmin,
  type CardTerminalDto,
} from "./useCardTerminals";

/** Polling of the list while the tab is visible (ui-routes.md "Admin: terminal list": 15 s). */
const POLL_MS = 15000;

/**
 * The admin list of card terminals (`/admin/kartenterminals`, `cardTerminals.manage`): search, the deactivated ones on a
 * switch, "Kartenterminal hinzufügen" and the rows. A new terminal opens its details page with the status message.
 */
export default function CardTerminalsPage() {
  const { state, reload } = useCardTerminalList(POLL_MS);
  const { add } = useCardTerminalsAdmin();
  const navigate = useNavigate();
  const location = useLocation();
  const [dialogOpen, setDialogOpen] = useState(false);
  const [showInactive, setShowInactive] = useState(false);
  const [search, setSearch] = useState("");
  // A message handed over by the details page (after removing or pairing) is shown once.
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

  const term = search.trim().toLocaleLowerCase("de");
  const terminals = useMemo<CardTerminalDto[]>(
    () => (state.status === "ready" ? state.terminals : []),
    [state],
  );
  const visible = useMemo(
    () =>
      terminals.filter(
        (terminal) =>
          (showInactive || terminal.isActive) &&
          (term === "" || terminal.name.toLocaleLowerCase("de").includes(term)),
      ),
    [terminals, showInactive, term],
  );

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("cardTerminals.title")}</h1>
      <ListToolbar
        searchLabel={t("cardTerminals.search.label")}
        searchPlaceholder={t("cardTerminals.search.placeholder")}
        search={search}
        onSearchChange={setSearch}
        showInactive={showInactive}
        onShowInactiveChange={setShowInactive}
        addLabel={t("cardTerminals.add")}
        onAdd={() => setDialogOpen(true)}
        addButtonRef={addButton}
      />
      <div aria-live="polite" className={styles.visuallyHidden}>
        {state.status === "ready" && term !== "" && visible.length > 0
          ? visible.length === 1
            ? t("cardTerminals.resultCount.one")
            : t("cardTerminals.resultCount.other", { count: visible.length })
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
        (terminals.length === 0 ? (
          <ViewState kind="empty" icon={CreditCardIcon} text={t("cardTerminals.empty")} />
        ) : visible.length === 0 ? (
          <ViewState
            kind="noMatch"
            icon={SearchIcon}
            text={term !== "" ? t("cardTerminals.noResults") : t("cardTerminals.onlyInactive")}
          />
        ) : (
          <CardTerminalList terminals={visible} />
        ))}
      <AddCardTerminalDialog
        open={dialogOpen}
        onCancel={() => setDialogOpen(false)}
        onSubmit={add}
        onDone={(result) => {
          setDialogOpen(false);
          navigate(`/admin/kartenterminals/${result.details.id}`, {
            state: {
              statusMessage: {
                tone: "success",
                // A lock attempt that proved nothing is no error: a short note points to the details page.
                text:
                  t("cardTerminals.paired", { name: result.details.name }) +
                  (result.details.menuLock.state === "unknown"
                    ? ` ${t("cardTerminals.lock.pairedNote")}`
                    : ""),
              },
            },
          });
        }}
      />
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
