import type { ReactNode, RefObject } from "react";
import { SlidersIcon } from "../../components/Icons";
import { Pagination } from "../../components/Pagination";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import { EntryTable } from "./EntryTable";
import type { useEntries } from "./useEntries";
import type { InventoryEntry } from "./types";
import styles from "./InventoryCapturePage.module.css";

interface EntriesPanelProps {
  entries: ReturnType<typeof useEntries>;
  showActions: boolean;
  renderActions: (entry: InventoryEntry) => ReactNode;
  /** The count line: focused after a page change. */
  countRef: RefObject<HTMLParagraphElement | null>;
  onPageChange: (page: number) => void;
}

/** The "Erfasste Artikel" list of the capture page: load/error states, count line, table and pagination. */
export function EntriesPanel({
  entries,
  showActions,
  renderActions,
  countRef,
  onPageChange,
}: EntriesPanelProps) {
  const data = entries.data;
  return (
    <div className={styles.entries}>
      <h2>{t("inventory.capture.entries.title")}</h2>
      {entries.error ? (
        <ViewState
          kind="error"
          text={
            entries.error.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: entries.error.traceId ?? "-" })
          }
          onRetry={entries.reload}
        />
      ) : !data ? (
        <ViewState kind="loading" />
      ) : (
        <>
          <p ref={countRef} tabIndex={-1} className={styles.count}>
            {t(
              data.matchCount === 1
                ? "inventory.capture.entries.count.one"
                : "inventory.capture.entries.count.other",
              { count: data.matchCount },
            )}
          </p>
          {data.items.length === 0 ? (
            <ViewState
              kind="empty"
              icon={SlidersIcon}
              text={t("inventory.capture.entries.empty")}
            />
          ) : (
            <EntryTable
              entries={data.items}
              newIds={entries.newIds}
              showActions={showActions}
              renderActions={renderActions}
              busy={entries.loading}
            />
          )}
          <Pagination page={data.page} pageCount={data.pageCount} onPageChange={onPageChange} />
        </>
      )}
    </div>
  );
}
