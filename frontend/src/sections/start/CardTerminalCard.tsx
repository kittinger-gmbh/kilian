import { useId } from "react";
import { Link } from "react-router";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { CardTerminalStatusBadge } from "../admin/cardTerminals/cardTerminalStatus";
import { useCardTerminalList } from "../admin/cardTerminals/useCardTerminals";
import styles from "./PrinterCard.module.css";

/** Same poll as the printers box and the admin list. */
const POLL_MS = 15_000;

/** The box "Kartenterminals" of the start page: one row per active terminal with its status. Shown with `cardTerminals.view`. */
export function CardTerminalCard() {
  const { hasPermission } = useSession();
  const { state } = useCardTerminalList(POLL_MS);
  const headingId = useId();
  const canManage = hasPermission("cardTerminals.manage");
  const terminals = state.status === "ready" ? state.terminals.filter((x) => x.isActive) : [];

  return (
    <section className={styles.card} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.title}>
        {t("cardTerminals.start.title")}
      </h2>
      {state.status === "loading" ? (
        <ViewState kind="loading" />
      ) : state.status === "error" ? (
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
        />
      ) : terminals.length === 0 ? (
        <p className={styles.empty}>
          {t("cardTerminals.start.empty")}{" "}
          {canManage && <Link to="/admin/kartenterminals">{t("cardTerminals.start.setUp")}</Link>}
        </p>
      ) : (
        <ul className={styles.list}>
          {terminals.map((terminal) => {
            const content = (
              <>
                <span className={styles.name}>{terminal.name}</span>
                <CardTerminalStatusBadge status={terminal.status} />
              </>
            );
            return (
              <li key={terminal.id}>
                {canManage ? (
                  <Link className={styles.row} to={`/admin/kartenterminals/${terminal.id}`}>
                    {content}
                  </Link>
                ) : (
                  <div className={styles.row}>{content}</div>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}
