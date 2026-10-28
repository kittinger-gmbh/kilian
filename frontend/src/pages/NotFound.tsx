import { Link } from "react-router";
import { t } from "../i18n/de";
import { ErrorVersion } from "../shell/VersionLabel";
import styles from "./NotFound.module.css";

/** Shown for any path that matches no route. */
export function NotFound() {
  return (
    <div className={styles.page}>
      <h1>{t("error.notFound.title")}</h1>
      <p>{t("error.notFound.body")}</p>
      <ErrorVersion />
      <Link to="/start" className={styles.link}>
        {t("error.backToStart")}
      </Link>
    </div>
  );
}
