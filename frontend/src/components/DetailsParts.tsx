import type { ReactNode } from "react";
import { t } from "../i18n/de";
import { BackLink } from "./BackLink";
import { formatDate, formatTime } from "./formatStamp";
import type { Stamp } from "./HistoryList";
import type { DetailsState } from "./useDetails";
import styles from "./DetailsPage.module.css";
import { Badge } from "./Badge";
import { ViewState } from "./ViewState";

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
      {state.status === "loading" && <ViewState kind="loading" />}
      {state.status === "gone" && <ViewState kind="error" alert text={goneText} />}
      {state.status === "error" && (
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={onRetry}
        />
      )}
    </section>
  );
}

/** `h1` with the "Deaktiviert" badge (and an optional further `badge`) next to the row actions. */
export function DetailsHeader({
  headingId,
  title,
  isActive,
  badge,
  children,
}: {
  headingId: string;
  title: string;
  isActive: boolean;
  badge?: ReactNode;
  children: ReactNode;
}) {
  return (
    <div className={styles.titleRow}>
      <h1 id={headingId} className={styles.title}>
        <span>{title}</span> {badge} {!isActive && <Badge>{t("common.status.inactive")}</Badge>}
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

/** The created / last changed stamps between two horizontal lines. */
export function Stamps({ created, lastChanged }: { created: Stamp; lastChanged: Stamp }) {
  return (
    <div className={styles.stamps} role="group" aria-label={t("common.details.stamps")}>
      <Fields
        items={[
          [t("common.details.created"), stampText(created)],
          [t("common.details.lastChanged"), stampText(lastChanged)],
        ]}
      />
    </div>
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
      <Stamps created={created} lastChanged={lastChanged} />
    </>
  );
}
