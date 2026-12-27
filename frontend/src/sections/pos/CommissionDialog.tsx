import { useEffect, useRef, useState } from "react";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import formStyles from "../../components/FormDialog.module.css";
import { ArrowLeftIcon, PlusIcon } from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import { useDialogShell } from "../../components/useDialogShell";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import { formatSellingPrice } from "../../lib/formatSellingPrice";
import type { CommissionArticle, CommissionGroup } from "./types";
import { usePosApi } from "./usePosApi";
import styles from "./CommissionDialog.module.css";

/** "Kommissionsware" at the till (feature 017, US2): subcategory tiles, then the articles of the chosen one. */
export interface CommissionDialogProps {
  open: boolean;
  /** A plus icon of the list; the page adds the article and closes the dialog. */
  onPick: (article: CommissionArticle) => void;
  /** "Abbrechen" and Escape. */
  onClose: () => void;
}

export function CommissionDialog({ open, onPick, onClose }: CommissionDialogProps) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);
  return (
    <dialog
      {...dialogProps}
      className={`${formStyles.dialog} ${styles.dialog}`}
      data-density="touch"
    >
      {/* Mounted per opening: the tiles are shown first and the list is read again (research R10). */}
      {open && <Content titleId={titleId} onPick={onPick} onClose={onClose} />}
    </dialog>
  );
}

type Answer =
  | { status: "loading" }
  | { status: "failed"; network: boolean; traceId: string }
  | { status: "ready"; groups: CommissionGroup[] };

function Content({
  titleId,
  onPick,
  onClose,
}: {
  titleId: string;
  onPick: (article: CommissionArticle) => void;
  onClose: () => void;
}) {
  const api = usePosApi();
  const [answer, setAnswer] = useState<Answer>({ status: "loading" });
  const [attempt, setAttempt] = useState(0);
  const [chosenId, setChosenId] = useState<string | null>(null);
  const backRef = useRef<HTMLButtonElement>(null);
  const tiles = useRef(new Map<string, HTMLButtonElement>());
  // The tile to return to after "Zurück zur Auswahl".
  const lastId = useRef<string | null>(null);

  useEffect(() => {
    let current = true;
    api.getCommissionArticles().then(
      (groups) => {
        if (current) setAnswer({ status: "ready", groups });
      },
      (error: unknown) => {
        if (current && !(error instanceof SessionExpiredError)) {
          setAnswer({
            status: "failed",
            network: error instanceof NetworkError,
            traceId: error instanceof ApiError ? (error.traceId ?? "-") : "-",
          });
        }
      },
    );
    return () => {
      current = false;
    };
  }, [api, attempt]);

  const groups = answer.status === "ready" ? answer.groups : [];
  const chosen = groups.find((group) => group.id === chosenId) ?? null;

  // The focused button disappears with every change of view: the back button, or the tile that was opened, takes over.
  const ready = answer.status === "ready";
  useEffect(() => {
    if (!ready) return;
    if (chosenId !== null) {
      backRef.current?.focus();
    } else {
      const [first] = tiles.current.values();
      (tiles.current.get(lastId.current ?? "") ?? first)?.focus();
    }
  }, [ready, chosenId]);

  let body;
  if (answer.status === "loading") {
    body = <ViewState kind="loading" />;
  } else if (answer.status === "failed") {
    body = (
      <ViewState
        kind="error"
        alert
        text={
          answer.network
            ? t("error.network.body")
            : t("error.unexpected.body", { traceId: answer.traceId })
        }
        onRetry={() => {
          setAnswer({ status: "loading" });
          setAttempt((value) => value + 1);
        }}
      />
    );
  } else if (chosen) {
    body = (
      <>
        <button
          ref={backRef}
          type="button"
          tabIndex={0}
          className={styles.back}
          onClick={() => setChosenId(null)}
        >
          <ArrowLeftIcon size={20} /> {t("pos.commission.back")}
        </button>
        <ul className={styles.list}>
          {chosen.articles.map((article) => (
            <li key={article.id} className={styles.row}>
              <span className={styles.name}>{article.name}</span>
              <span className={styles.price}>{formatSellingPrice(article.sellingPrice)}</span>
              <RowActionButton
                label={t("pos.commission.add", { name: article.name })}
                tone="accent"
                icon={<PlusIcon size={20} />}
                onClick={() => onPick(article)}
              />
            </li>
          ))}
        </ul>
      </>
    );
  } else if (groups.length === 0) {
    body = <ViewState kind="empty" text={t("pos.commission.empty")} />;
  } else {
    body = (
      <div className={styles.tiles}>
        {groups.map((group) => (
          <button
            key={group.id}
            ref={(element) => {
              if (element) tiles.current.set(group.id, element);
              else tiles.current.delete(group.id);
            }}
            type="button"
            tabIndex={0}
            className={styles.tile}
            data-touch="primary"
            onClick={() => {
              lastId.current = group.id;
              setChosenId(group.id);
            }}
          >
            <span className={styles.tileName}>{group.name}</span>
            <span className={styles.tileCount}>
              {t("pos.commission.count", { count: group.articles.length })}
            </span>
          </button>
        ))}
      </div>
    );
  }

  return (
    <>
      <h2 id={titleId} className={formStyles.title}>
        {chosen ? chosen.name : t("pos.commission.title")}
      </h2>
      {body}
      <div className={formStyles.actions}>
        <button type="button" tabIndex={0} onClick={onClose}>
          {t("common.cancel")}
        </button>
      </div>
    </>
  );
}
