import { useId, useState } from "react";
import { t } from "../../../../i18n/de";
import type { StatusMessage } from "../../../../components/StatusBar";
import { refusalText, stampTime } from "./fiscalTexts";
import { useRegisterFiscal, type RegisterFiscal } from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/** The fiskaltrust portal, where the DEP-7 export of the queue is made. */
export const FISKALTRUST_PORTAL_URL = "https://portal.fiskaltrust.eu";

const STATUS_KEY = {
  requested: "fiscal.dep.status.requested",
  ready: "fiscal.dep.status.ready",
  failed: "fiscal.dep.status.failed",
  externalPortal: "fiscal.dep.status.externalPortal",
} as const;

const pad = (n: number) => String(n).padStart(2, "0");

/** A local calendar date as `yyyy-MM-dd`, the form the period fields and the request use. */
const isoDay = (date: Date) =>
  `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;

/** `yyyy-MM-dd` as `dd.MM.yyyy`. */
const dayText = (day: string) => {
  const [year, month, date] = day.split("-");
  return `${date}.${month}.${year}`;
};

/** The day after `day` (`yyyy-MM-dd`). */
const nextDay = (day: string) => {
  const [year, month, date] = day.split("-").map(Number);
  return isoDay(new Date(year!, month! - 1, date! + 1));
};

/**
 * The default period of the marking: from the day after the latest marked period, else from the first day of the
 * fiscalization (the start receipt), up to `today`.
 */
export function defaultPeriod(
  fiscal: Pick<RegisterFiscal, "exports" | "startReceipt">,
  today: Date,
): { from: string; to: string } {
  const to = isoDay(today);
  const lastTo = fiscal.exports.map((item) => item.to).sort()[fiscal.exports.length - 1];
  if (lastTo !== undefined) {
    const from = nextDay(lastTo);
    return { from: from > to ? to : from, to };
  }
  const start = fiscal.startReceipt?.recordedAt;
  return { from: start ? isoDay(new Date(start)) : to, to };
}

/**
 * Section "DEP-Export" of the Fiskalisierung tab (ui-routes.md "Admin: Kassa › Fiskalisierung"): the export is made in the
 * fiskaltrust portal (portal link, short steps); here the period is marked with "Als exportiert markieren" and past markings
 * are listed.
 */
export function FiscalExports({
  registerId,
  fiscal,
  onChanged,
  onMessage,
}: {
  registerId: string;
  fiscal: RegisterFiscal;
  /** Reload the tab: the list shows the marking once it is saved. */
  onChanged: () => void;
  onMessage: (message: StatusMessage) => void;
}) {
  const { markExportDone } = useRegisterFiscal();
  const [initial] = useState(() => defaultPeriod(fiscal, new Date()));
  const [from, setFrom] = useState(initial.from);
  const [to, setTo] = useState(initial.to);
  const [busy, setBusy] = useState(false);
  const headingId = useId();
  const fromId = useId();
  const toId = useId();
  const historyId = useId();

  const markDone = async () => {
    setBusy(true);
    const result = await markExportDone(registerId, { from, to });
    setBusy(false);
    if (result.kind === "saved") {
      onMessage({ tone: "success", text: t("fiscal.dep.marked") });
      onChanged();
      return;
    }
    onMessage({
      tone: "error",
      text: result.kind === "refused" ? refusalText(result.code) : t("fiscal.actionFailed"),
    });
  };

  return (
    <section className={styles.group} aria-labelledby={headingId}>
      <h2 id={headingId}>{t("fiscal.dep.title")}</h2>
      <p>{t("fiscal.dep.portalText")}</p>
      <p className={styles.hint}>{t("fiscal.dep.portalSteps")}</p>
      <p>
        <a
          className={styles.secondary}
          href={FISKALTRUST_PORTAL_URL}
          target="_blank"
          rel="noopener noreferrer"
          aria-label={`${t("fiscal.dep.portalLink")} ${t("fiscal.dep.portalLink.newTab")}`}
        >
          {t("fiscal.dep.portalLink")}
        </a>
      </p>
      <div className={styles.exportForm}>
        <div className={styles.field}>
          <label htmlFor={fromId}>{t("fiscal.dep.from")}</label>
          <input
            id={fromId}
            type="date"
            value={from}
            disabled={busy}
            onChange={(event) => setFrom(event.target.value)}
          />
        </div>
        <div className={styles.field}>
          <label htmlFor={toId}>{t("fiscal.dep.to")}</label>
          <input
            id={toId}
            type="date"
            value={to}
            disabled={busy}
            onChange={(event) => setTo(event.target.value)}
          />
        </div>
        <button
          type="button"
          tabIndex={0}
          className={styles.secondary}
          disabled={busy || from === "" || to === ""}
          onClick={() => void markDone()}
        >
          {t("fiscal.dep.markDone")}
        </button>
      </div>

      {fiscal.exports.length > 0 && (
        <>
          <h3 id={historyId}>{t("fiscal.dep.history")}</h3>
          {/* The table scrolls sideways on phones: it is a named region that keyboard users can reach (axe scrollable-region-focusable). */}
          <div
            className={styles.tableWrap}
            role="region"
            aria-labelledby={historyId}
            // eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex -- a scrollable named region must be focusable
            tabIndex={0}
          >
            <table className={styles.table} aria-labelledby={historyId}>
              <thead>
                <tr>
                  <th scope="col">{t("fiscal.dep.col.createdAt")}</th>
                  <th scope="col">{t("fiscal.dep.col.period")}</th>
                  <th scope="col">{t("fiscal.dep.col.by")}</th>
                  <th scope="col">{t("fiscal.dep.col.status")}</th>
                </tr>
              </thead>
              <tbody>
                {fiscal.exports.map((item) => (
                  <tr key={item.id}>
                    <td>{stampTime(item.requested.at)}</td>
                    <td>{`${dayText(item.from)} – ${dayText(item.to)}`}</td>
                    <td>{item.requested.by}</td>
                    <td>{t(STATUS_KEY[item.status])}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </section>
  );
}
