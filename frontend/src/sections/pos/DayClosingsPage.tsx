import { useEffect, useId, useState } from "react";
import { Link, useParams, useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import tableStyles from "../../components/ListTable.module.css";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { Pagination } from "../../components/Pagination";
import { formatEuro } from "../../lib/formatEuro";
import { germanDate } from "./posFormat";
import { useClosingsApi, type ClosingListItem, type ClosingListPage } from "./useClosingsApi";
import { usePosApi } from "./usePosApi";
import { RegisterBar } from "./RegisterBar";
import styles from "./DayClosingsPage.module.css";
import { ViewState } from "../../components/ViewState";
import { Badge } from "../../components/Badge";

/** Closings per page (contract: paged 50, newest first). */
const PAGE_SIZE = 50;

type Answer =
  | { key: string; status: "ready"; list: ClosingListPage }
  | { key: string; status: "gone" }
  | { key: string; status: "error"; network: boolean; traceId?: string };

/**
 * The closings of a register (`/kassa/:id/tagesabschluesse`, feature 010): newest first, 50 per page. The page lives in
 * the address (guideline 3d): `page`, left out on page 1. A page change replaces the history entry. A row opens the
 * overview of that day; the latest closing of today offers "Tag wieder öffnen" when the server allows it (`canReopen`).
 */
export function DayClosingsPage() {
  const { id = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const page = parsePage(params.get("page"));
  const changePage = (next: number) => {
    const updated = new URLSearchParams(params);
    if (next > 1) {
      updated.set("page", String(next));
    } else {
      updated.delete("page");
    }
    setParams(updated, { replace: true });
  };
  return <Closings key={id} registerId={id} page={page} onPageChange={changePage} />;
}

/** The page of the address: a whole number from 1; anything else is the first page. */
function parsePage(value: string | null): number {
  const page = Number(value);
  return Number.isInteger(page) && page >= 1 ? page : 1;
}

function Closings({
  registerId,
  page,
  onPageChange,
}: {
  registerId: string;
  page: number;
  onPageChange: (page: number) => void;
}) {
  const closingsApi = useClosingsApi();
  const posApi = usePosApi();
  const headingId = useId();
  const [attempt, setAttempt] = useState(0);
  const [answer, setAnswer] = useState<Answer | null>(null);
  const [registerName, setRegisterName] = useState<string | null>(null);
  // The closing the person asked to reopen; the confirmation is shown while it is set.
  const [pending, setPending] = useState<ClosingListItem | null>(null);
  // The request of this page and attempt; an answer for another request is not shown as the current one.
  const requestKey = `${page}|${attempt}`;

  useEffect(() => {
    let current = true;
    const key = `${page}|${attempt}`;
    closingsApi.listClosings(registerId, page).then(
      (list) => {
        if (current) setAnswer({ key, status: "ready", list });
      },
      (error: unknown) => {
        if (!current || error instanceof SessionExpiredError) return;
        if (error instanceof ApiError && error.status === 404) {
          setAnswer({ key, status: "gone" });
          return;
        }
        setAnswer({
          key,
          status: "error",
          network: error instanceof NetworkError,
          traceId: error instanceof ApiError ? (error.traceId ?? undefined) : undefined,
        });
      },
    );
    return () => {
      current = false;
    };
  }, [closingsApi, registerId, page, attempt]);

  useEffect(() => {
    let current = true;
    posApi.getRegister(registerId).then(
      (register) => {
        if (current) setRegisterName(register.name);
      },
      () => {
        // The list shows its own answer; without the name the heading stays generic.
      },
    );
    return () => {
      current = false;
    };
  }, [posApi, registerId]);

  useEffect(() => {
    if (registerName !== null) {
      document.title = `${t("pos.closings.title", { register: registerName })} – KILIAN`;
    }
  }, [registerName]);

  const shown = answer;
  if (shown === null) {
    return (
      <div data-density="touch">
        <ViewState kind="loading" />
      </div>
    );
  }
  if (shown.status === "gone") {
    return (
      <div data-density="touch">
        <ViewState kind="error" alert text={t("registers.details.gone")} />
      </div>
    );
  }
  if (shown.status === "error") {
    return (
      <div data-density="touch">
        <ViewState
          kind="error"
          text={
            shown.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: shown.traceId ?? "-" })
          }
          onRetry={() => setAttempt((current) => current + 1)}
        />
      </div>
    );
  }

  const { list } = shown;
  const pageCount = Math.max(1, Math.ceil(list.totalCount / PAGE_SIZE));

  const confirmReopen = async (): Promise<boolean> => {
    if (pending === null) return false;
    try {
      await closingsApi.reopenClosing(registerId, pending.id);
    } catch {
      // The confirmation stays open and shows the failure.
      return true;
    }
    setPending(null);
    setAttempt((current) => current + 1);
    return false;
  };

  return (
    <section
      className={styles.page}
      data-density="touch"
      aria-labelledby={headingId}
      aria-busy={shown.key !== requestKey}
    >
      <RegisterBar name={registerName} />
      <h1 id={headingId} className={styles.title}>
        {t("pos.closings.title", { register: registerName ?? "" })}
      </h1>
      <table className={tableStyles.table}>
        <colgroup>
          <col className={styles.colDate} />
          <col className={styles.colAmount} />
          <col className={styles.colAmount} />
          <col className={styles.colAmount} />
          <col />
        </colgroup>
        <thead>
          <tr>
            <th scope="col">{t("pos.closings.col.date")}</th>
            <th scope="col" className={tableStyles.numeric}>
              {t("pos.closings.col.target")}
            </th>
            <th scope="col" className={tableStyles.numeric}>
              {t("pos.closings.col.counted")}
            </th>
            <th scope="col" className={tableStyles.numeric}>
              {t("pos.closings.col.turnover")}
            </th>
            <th scope="col">{t("pos.closings.col.closedBy")}</th>
          </tr>
        </thead>
        <tbody>
          {list.items.map((closing) => (
            <ClosingRow
              key={closing.id}
              registerId={registerId}
              closing={closing}
              onReopen={() => setPending(closing)}
            />
          ))}
        </tbody>
      </table>
      <Pagination page={list.page} pageCount={pageCount} onPageChange={onPageChange} />
      <ConfirmDialog
        open={pending !== null}
        title={t("pos.closings.reopen.title")}
        body={<p>{t("pos.closings.reopen.body")}</p>}
        confirmLabel={t("pos.closings.reopen.confirm")}
        tone="accent"
        onCancel={() => setPending(null)}
        onConfirm={confirmReopen}
      />
    </section>
  );
}

function ClosingRow({
  registerId,
  closing,
  onReopen,
}: {
  registerId: string;
  closing: ClosingListItem;
  onReopen: () => void;
}) {
  return (
    <tr>
      <td className={tableStyles.labelled} data-label={t("pos.closings.col.date")}>
        <Link
          className={tableStyles.nameLink}
          to={`/kassa/${encodeURIComponent(registerId)}/tagesabschluss?${new URLSearchParams({ datum: closing.date })}`}
        >
          {germanDate(closing.date)}
        </Link>
        {closing.reopenedAt !== null && (
          <>
            {" "}
            <Badge>{t("pos.closings.reopened")}</Badge>
          </>
        )}
      </td>
      <td
        className={`${tableStyles.labelled} ${tableStyles.numeric}`}
        data-label={t("pos.closings.col.target")}
      >
        {formatEuro(closing.expected)}
      </td>
      <td
        className={`${tableStyles.labelled} ${tableStyles.numeric}`}
        data-label={t("pos.closings.col.counted")}
      >
        {formatEuro(closing.counted)}
      </td>
      <td
        className={`${tableStyles.labelled} ${tableStyles.numeric}`}
        data-label={t("pos.closings.col.turnover")}
      >
        {formatEuro(closing.figures.grossTurnover)}
        {closing.figures.clearingTotal != null && (
          <div>
            {t("pos.clearing.label")}: {formatEuro(closing.figures.clearingTotal)}
          </div>
        )}
        {closing.figures.cardCount > 0 && (
          <div>
            {t("pos.closings.cardLine", {
              amount: formatEuro(closing.figures.cardTurnover),
              count: closing.figures.cardCount,
            })}
          </div>
        )}
      </td>
      <td className={tableStyles.labelled} data-label={t("pos.closings.col.closedBy")}>
        <span>{`${closing.closedBy}, ${formatTime(closing.closedAt)}`}</span>
        {closing.canReopen && (
          <div>
            <button type="button" tabIndex={0} className={styles.reopen} onClick={onReopen}>
              {t("pos.banner.reopen")}
            </button>
          </div>
        )}
      </td>
    </tr>
  );
}
