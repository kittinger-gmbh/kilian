import { useCallback, useEffect, useRef, useState } from "react";
import { Link } from "react-router";
import type { components } from "../../api/schema";
import { SessionExpiredError, type ApiClient } from "../../api/client";
import { EyeIcon } from "../../components/Icons";
import tableStyles from "../../components/ListTable.module.css";
import rowStyles from "../../components/RowActionButton.module.css";
import { formatDate, formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { formatSignedQuantity } from "../../lib/formatQuantity";
import { movementRefName } from "../stock/movementName";
import styles from "./ArticleMovements.module.css";
import { ViewState } from "../../components/ViewState";

type ArticleMovementPage = components["schemas"]["ArticleMovementPage"];
type ArticleMovementRow = components["schemas"]["ArticleMovementRow"];

type State =
  | { status: "idle" }
  | { status: "loading" }
  | { status: "error" }
  | {
      status: "ready";
      rows: ArticleMovementRow[];
      page: number;
      pageCount: number;
      more: "idle" | "loading" | "error";
    };

/**
 * The finalized movements that changed the stock of one article (`GET /api/articles/{id}/stock-movements`), newest first. Nothing is
 * requested until `active` is true (the section was expanded once); the rows are kept when it is folded again.
 */
export function ArticleMovements({
  api,
  articleId,
  active,
  commission = false,
}: {
  api: ApiClient;
  articleId: string;
  active: boolean;
  /** A commission article: its sales and cancellations are listed with their count (column "Anzahl") and no stock change (feature 017). */
  commission?: boolean;
}) {
  const [state, setState] = useState<State>({ status: "idle" });
  const [attempt, setAttempt] = useState(0);
  const requested = useRef<string | null>(null);

  const read = useCallback(
    (page: number) =>
      api.getJson<ArticleMovementPage>(
        `/api/articles/${encodeURIComponent(articleId)}/stock-movements?page=${page}`,
      ),
    [api, articleId],
  );

  useEffect(() => {
    if (!active) return;
    const key = `${articleId}:${attempt}`;
    if (requested.current === key) return;
    requested.current = key;
    setState({ status: "loading" });
    read(1).then(
      (data) =>
        setState({
          status: "ready",
          rows: data.items,
          page: Number(data.page),
          pageCount: Number(data.pageCount),
          more: "idle",
        }),
      (error: unknown) => {
        if (!(error instanceof SessionExpiredError)) setState({ status: "error" });
      },
    );
  }, [active, articleId, attempt, read]);

  const loadMore = () => {
    if (state.status !== "ready") return;
    const { page, rows, pageCount } = state;
    setState({ ...state, more: "loading" });
    read(page + 1).then(
      (data) =>
        setState({
          status: "ready",
          rows: [...rows, ...data.items],
          page: page + 1,
          pageCount,
          more: "idle",
        }),
      (error: unknown) => {
        if (!(error instanceof SessionExpiredError)) setState({ ...state, more: "error" });
      },
    );
  };

  // Nothing before the first expand: a hidden "Wird geladen …" would still be in the page.
  if (state.status === "idle") return null;
  if (state.status === "loading") {
    return <ViewState kind="loading" />;
  }
  if (state.status === "error") {
    return (
      <ViewState
        kind="error"
        text={t("articles.details.movements.loadFailed")}
        onRetry={() => {
          requested.current = null;
          setAttempt((n) => n + 1);
        }}
      />
    );
  }
  if (state.rows.length === 0) {
    return <p className={styles.status}>{t("articles.details.movements.none")}</p>;
  }
  return (
    <>
      <table className={tableStyles.table}>
        <caption className={tableStyles.visuallyHidden}>{t("stock.movements.title")}</caption>
        <colgroup>
          <col className={styles.date} />
          <col className={styles.type} />
          <col />
          <col />
          <col className={styles.change} />
          <col className={styles.actionsColumn} />
        </colgroup>
        <thead>
          <tr>
            <th scope="col">{t("articles.details.movements.date")}</th>
            <th scope="col">{t("stock.list.column.type")}</th>
            <th scope="col">{t("stock.list.column.reason")}</th>
            <th scope="col">{t("articles.details.stock.location")}</th>
            <th scope="col" className={tableStyles.numeric}>
              {commission
                ? t("articles.details.movements.count")
                : t("articles.details.movements.change")}
            </th>
            <th scope="col" className={tableStyles.actionsHeader}>
              {t("stock.list.column.actions")}
            </th>
          </tr>
        </thead>
        <tbody>
          {state.rows.map((row) => (
            <MovementRow
              key={`${row.movement.id}:${row.location.id}`}
              row={row}
              commission={commission}
            />
          ))}
        </tbody>
      </table>
      {state.page < state.pageCount && (
        <div className={styles.more}>
          <button
            type="button"
            tabIndex={0}
            className={styles.moreButton}
            onClick={loadMore}
            disabled={state.more === "loading"}
          >
            {t("articles.details.movements.more")}
          </button>
          {state.more === "loading" && <span role="status">{t("loading")}</span>}
          {state.more === "error" && (
            <span role="alert">{t("articles.details.movements.loadFailed")}</span>
          )}
        </div>
      )}
    </>
  );
}

function MovementRow({ row, commission }: { row: ArticleMovementRow; commission: boolean }) {
  const { movement, location } = row;
  const title = movementRefName(movement);
  const label = t("stock.list.action.view.label", { title });
  // The finalized section dates a movement by its effective time (research R3); `finalizedAt` carries the same value.
  const at = movement.effectiveAt ?? row.finalizedAt;
  return (
    <tr>
      <td className={tableStyles.labelled} data-label={t("articles.details.movements.date")}>
        {`${formatDate(at)} ${formatTime(at)}`}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.type")}>
        {t(`stock.type.${movement.type}`)}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.reason")}>
        {row.reason.name}
      </td>
      <td className={tableStyles.labelled} data-label={t("articles.details.stock.location")}>
        {location.name}
        {!location.isActive && ` ${t("articles.details.inactiveReference")}`}
      </td>
      <td
        className={tableStyles.numeric}
        data-label={
          commission
            ? t("articles.details.movements.count")
            : t("articles.details.movements.change")
        }
      >
        {commission
          ? row.count === null
            ? ""
            : formatSignedQuantity(Number(row.count))
          : formatSignedQuantity(Number(row.change))}
      </td>
      <td className={tableStyles.actions}>
        <Link
          to={`/start/lagerbewegungen/${movement.id}`}
          className={rowStyles.button}
          data-tone="neutral"
          aria-label={label}
          title={label}
        >
          <EyeIcon />
        </Link>
      </td>
    </tr>
  );
}
