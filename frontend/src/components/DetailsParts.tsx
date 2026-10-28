import type { ReactNode } from "react";
import { t } from "../i18n/de";
import { BackLink } from "./BackLink";
import { formatDate, formatTime } from "./formatStamp";
import type { Stamp } from "./HistoryList";
import type { DetailsState } from "./useDetails";
import styles from "./DetailsPage.module.css";

export { styles as detailsStyles };

function stampText(stamp: Stamp): string {
  const params = { date: formatDate(stamp.at), time: formatTime(stamp.at) };
  return stamp.by
    ? t("common.details.stamp", { ...params, name: stamp.by })
    : t("common.history.entry.when", params);
}

/** Back link, heading and a message for the loading, gone and error states of a details page. */
export function DetailsPlaceholder({
  state,
  fallback,
  title,
  goneText,
  onRetry,
}: {
  state: Exclude<DetailsState<unknown>, { status: "ready" }>;
  fallback: string;
  title: string;
  goneText: string;
  onRetry: () => void;
}) {
  return (
    <section className={styles.page}>
      <BackLink fallback={fallback} />
      <h1>{title}</h1>
      {state.status === "loading" && <p>{t("loading")}</p>}
      {state.status === "gone" && <p role="alert">{goneText}</p>}
      {state.status === "error" && (
        <div className={styles.error}>
          <p>
            {state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })}
          </p>
          <button type="button" onClick={onRetry}>
            {t("error.retry")}
          </button>
        </div>
      )}
    </section>
  );
}

/** `h1` with the "Deaktiviert" badge next to the row actions. */
export function DetailsHeader({
  headingId,
  title,
  isActive,
  children,
}: {
  headingId: string;
  title: string;
  isActive: boolean;
  children: ReactNode;
}) {
  return (
    <div className={styles.titleRow}>
      <h1 id={headingId} className={styles.title}>
        <span>{title}</span>{" "}
        {!isActive && <span className={styles.badge}>{t("common.status.inactive")}</span>}
      </h1>
      <div className={styles.actions}>{children}</div>
    </div>
  );
}

/** A `<dl>` of fields; `items` are [term, value] pairs. */
export function Fields({ items }: { items: readonly (readonly [string, ReactNode])[] }) {
  return (
    <dl className={styles.details}>
      {items.map(([term, value]) => (
        <div key={term}>
          <dt>{term}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

/** The status block and the created / last changed stamps. */
export function StatusAndStamps({
  isActive,
  extra = [],
  created,
  lastChanged,
}: {
  isActive: boolean;
  extra?: readonly (readonly [string, ReactNode])[];
  created: Stamp;
  lastChanged: Stamp;
}) {
  return (
    <>
      <Fields
        items={[
          [t("common.status"), t(isActive ? "common.status.active" : "common.status.inactive")],
          ...extra,
        ]}
      />
      <div className={styles.stamps} role="group" aria-label={t("common.details.stamps")}>
        <Fields
          items={[
            [t("common.details.created"), stampText(created)],
            [t("common.details.lastChanged"), stampText(lastChanged)],
          ]}
        />
      </div>
    </>
  );
}
