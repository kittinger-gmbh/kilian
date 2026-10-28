import { Link } from "react-router";
import { t } from "../i18n/de";
import { VersionInfo } from "../shell/VersionInfo";
import { useIsPhone } from "../shell/useIsPhone";
import styles from "./NotFound.module.css";

/** Shown for any path that matches no route. */
export function NotFound() {
  const isPhone = useIsPhone();
  return (
    <div className={styles.page}>
      <h1>{t("error.notFound.title")}</h1>
      <p>{t("error.notFound.body")}</p>
      <Link to="/start" className={styles.link}>
        {t("error.backToStart")}
      </Link>
      {/* On desktop the shell already shows the version in the corner. */}
      {isPhone && <VersionInfo variant="page" />}
    </div>
  );
}
