import { getReleaseVersion, shortVersion } from "../config/releaseVersion";
import { t } from "../i18n/de";
import styles from "./VersionLabel.module.css";

/** Short version for the shell (desktop bottom right, phone menu bottom); the full one is the tooltip. */
export function VersionLabel() {
  const version = getReleaseVersion();
  if (!version) {
    return null;
  }
  return (
    <span className={styles.label} title={version}>
      {t("version.short", { version: shortVersion(version) })}
    </span>
  );
}

/** Full version below an error message, so support requests can name the exact build. */
export function ErrorVersion() {
  const version = getReleaseVersion();
  if (!version) {
    return null;
  }
  return <p className={styles.full}>{t("version.full", { version })}</p>;
}
