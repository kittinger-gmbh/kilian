import { useReleaseVersion } from "../config/releaseVersion";
import { t } from "../i18n/de";
import styles from "./VersionInfo.module.css";

interface VersionInfoProps {
  /** `corner`: fixed bottom-right on desktop. `menu`: bottom of the phone menu. `page`: on error and status pages. */
  variant: "corner" | "menu" | "page";
}

/** The release version, so a bug report can say which build was used. Plain selectable text. */
export function VersionInfo({ variant }: VersionInfoProps) {
  const version = useReleaseVersion();
  return <p className={`${styles.version} ${styles[variant]}`}>{t("app.version", { version })}</p>;
}
