import { useEffect, useState } from "react";
import { Link } from "react-router";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import type { Register } from "./types";
import { useClosingsApi } from "./useClosingsApi";
import { usePosApi } from "./usePosApi";
import styles from "./SalePage.module.css";

/** yyyy-MM-dd as dd.MM.yyyy. */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return year && month && day ? `${day}.${month}.${year}` : iso;
}

/**
 * The register cannot sell: a banner instead of the scan field. A closed day offers "Tag wieder öffnen" when the server
 * allows it (`canReopen` of the overview's day); a missing closing opens the closing screen.
 */
export function SaleBanner({
  register,
  registerId,
  onReopened,
}: {
  register: Register;
  registerId: string;
  onReopened: (date: string) => void;
}) {
  if (!register.isActive) {
    return <p className={styles.banner}>{t("pos.refusal.registerInactive")}</p>;
  }
  if (register.dayStatus === "closingMissing") {
    return (
      <p className={styles.banner}>
        {t("pos.banner.closingMissing", {
          date: register.openDayDate ? germanDate(register.openDayDate) : "",
        })}{" "}
        <Link to={`/kassa/${encodeURIComponent(registerId)}/tagesabschluss`}>
          {t("pos.banner.toClosing")}
        </Link>
      </p>
    );
  }
  return <ClosedBanner registerId={registerId} onReopened={onReopened} />;
}

interface ClosedDay {
  closingId: string | null;
  canReopen: boolean;
  date: string;
}

/** The banner of a closed day; the day and the reopen permission come from the server's overview. */
function ClosedBanner({
  registerId,
  onReopened,
}: {
  registerId: string;
  onReopened: (date: string) => void;
}) {
  const api = usePosApi();
  const closingsApi = useClosingsApi();
  // `null` while loading; `"failed"` when the overview is not available (the banner then offers no reopen).
  const [day, setDay] = useState<ClosedDay | "failed" | null>(null);
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    let current = true;
    api.getOverview(registerId, { page: 1 }).then(
      (overview) => {
        if (!current) return;
        setDay(
          overview.day
            ? {
                closingId: overview.day.closingId ?? null,
                canReopen: overview.day.canReopen ?? false,
                date: overview.day.date,
              }
            : "failed",
        );
      },
      () => {
        if (current) setDay("failed");
      },
    );
    return () => {
      current = false;
    };
  }, [api, registerId]);

  if (day === null) {
    return <ViewState kind="loading" />;
  }
  const closingId = day === "failed" ? null : day.closingId;
  const reopenable = day !== "failed" && day.canReopen && closingId !== null;

  const confirmReopen = async (): Promise<boolean> => {
    if (day === "failed" || closingId === null) return false;
    try {
      await closingsApi.reopenClosing(registerId, closingId);
    } catch {
      // The confirmation stays open and shows the failure.
      return true;
    }
    setConfirming(false);
    onReopened(day.date);
    return false;
  };

  return (
    <div className={styles.banner}>
      <p className={styles.bannerText}>{t("pos.banner.closed")}</p>
      {reopenable && (
        <button
          type="button"
          tabIndex={0}
          className={styles.bannerAction}
          onClick={() => setConfirming(true)}
        >
          {t("pos.banner.reopen")}
        </button>
      )}
      <ConfirmDialog
        open={confirming}
        title={t("pos.closings.reopen.title")}
        body={<p>{t("pos.closings.reopen.body")}</p>}
        confirmLabel={t("pos.closings.reopen.confirm")}
        tone="accent"
        onCancel={() => setConfirming(false)}
        onConfirm={confirmReopen}
      />
    </div>
  );
}
