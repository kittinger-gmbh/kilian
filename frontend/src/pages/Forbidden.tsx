import { Link } from "react-router";
import { t } from "../i18n/de";
import { VersionInfo } from "../shell/VersionInfo";
import { useIsPhone } from "../shell/useIsPhone";
import styles from "./NotFound.module.css";

/** Shown inside the shell when a known route needs a permission the user lacks. */
export function Forbidden() {
  const isPhone = useIsPhone();
  return (
    <div className={styles.page}>
      <h1>{t("error.forbidden.title")}</h1>
      <p>{t("error.forbidden.body")}</p>
      <Link to="/start" className={styles.link}>
        {t("error.backToStart")}
      </Link>
      {/* On desktop the shell already shows the version in the corner. */}
      {isPhone && <VersionInfo variant="page" />}
    </div>
  );
}
