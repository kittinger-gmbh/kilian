import { Link } from "react-router";
import { t } from "../i18n/de";
import { ErrorVersion } from "../shell/VersionLabel";
import styles from "./NotFound.module.css";

/** Shown inside the shell when a known route needs a permission the user lacks. */
export function Forbidden() {
  return (
    <div className={styles.page}>
      <h1>{t("error.forbidden.title")}</h1>
      <p>{t("error.forbidden.body")}</p>
      <ErrorVersion />
      <Link to="/start" className={styles.link}>
        {t("error.backToStart")}
      </Link>
    </div>
  );
}
