import { useCallback, useMemo, useState, type CSSProperties, type ReactNode } from "react";
import { useLocation, useNavigate, useParams } from "react-router";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  createApiClient,
} from "../../api/client";
import { useAuth } from "../../auth/authContext";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import { LIST, MovementEditor } from "./MovementEditor";
import { MovementDetailsPage } from "./MovementDetailsPage";
import type { EditableMovementType, StockMovement } from "./types";
import { useEditorLists } from "./useEditorLists";
import { useMovement } from "./useMovement";
import styles from "./MovementEditorPage.module.css";

/** The status bar sits above the sticky action bar. */
const STATUS_BAR_OFFSET = "4.5rem";

/** Which type an entry route (`/start/lieferung`, …) starts. */
function typeOfPath(pathname: string): EditableMovementType {
  if (pathname.startsWith("/start/umlagern")) return "transfer";
  if (pathname.startsWith("/start/korrektur")) return "correction";
  return "delivery";
}

/**
 * The movement editor (`/start/lieferung`, `/start/umlagern`, `/start/korrektur`, `/start/lagerbewegungen/:id`; ui-routes
 * "Movement editor"). This component loads what is needed and chooses what to show; the editing itself is `MovementEditor`.
 */
export function MovementEditorPage() {
  const navigate = useNavigate();
  const { id } = useParams();
  const { pathname } = useLocation();
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const movement = useMovement(api, id);
  const { lists, reloadReasons } = useEditorLists(api);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);

  /**
   * The refusals of a draft (ui-routes "Conflicts"): 412 shows the current state the server sent, 404 leaves for the list,
   * `notDraft` shows the movement as it is now (finalized). Returns `false` for anything else, which stays with the caller.
   */
  const refusal = useCallback(
    (error: unknown): boolean => {
      if (error instanceof PreconditionFailedError) {
        const current = error.current as StockMovement | undefined;
        if (current) movement.replace(current);
        else movement.reload();
        setMessage({
          tone: "warning",
          text: t("stock.conflict.changed", { by: current?.lastChanged.by ?? "" }),
        });
        return true;
      }
      if (error instanceof NotFoundError) {
        void navigate(LIST, { state: { statusMessage: { tone: "error", text: t("stock.gone") } } });
        return true;
      }
      if (error instanceof ConflictError && error.code === "notDraft") {
        movement.reload();
        setMessage({ tone: "warning", text: t("stock.conflict.finalized") });
        return true;
      }
      if (error instanceof ConflictError && error.code === "headerLocked") {
        // The header cannot change while lines exist (the fields are disabled then): show the stored draft, which has the old values.
        movement.reload();
        setMessage({ tone: "warning", text: t("stock.error.headerLocked") });
        return true;
      }
      return false;
    },
    [movement, navigate, setMessage],
  );

  const { state } = movement;
  let body: ReactNode;
  if (state.status === "gone") {
    body = (
      <>
        <h1>{t("stock.movement.title")}</h1>
        <ViewState kind="error" alert text={t("stock.gone")} />
      </>
    );
  } else if (state.status === "ready" && state.movement.status === "finalized") {
    // A finalized movement shows its details page (US7); the details need none of the editor's lists.
    body = <MovementDetailsPage movement={state.movement} />;
  } else if (state.status === "error" || lists.status === "error") {
    body = (
      <>
        <h1>{t("stock.movement.title")}</h1>
        <ViewState kind="error" alert text={t("error.network.body")} />
      </>
    );
  } else if (state.status === "loading" || lists.status === "loading") {
    body = (
      <>
        <h1>{t("stock.movement.title")}</h1>
        <ViewState kind="loading" />
      </>
    );
  } else {
    body = (
      <MovementEditor
        key={movement.key}
        api={api}
        type={typeOfPath(pathname)}
        movement={state.status === "ready" ? state.movement : null}
        vendors={lists.vendors}
        locations={lists.locations}
        reasons={lists.reasons}
        setMessage={setMessage}
        onCreated={movement.markCreated}
        onFinalized={movement.replace}
        onRefusal={refusal}
        onReasonsStale={reloadReasons}
      />
    );
  }

  return (
    <section
      className={styles.page}
      style={{ "--status-bar-offset": STATUS_BAR_OFFSET } as CSSProperties}
    >
      {body}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
