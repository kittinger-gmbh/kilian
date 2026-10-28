import { Link, useLocation, useNavigate } from "react-router";
import { t } from "../i18n/de";
import { ArrowLeftIcon } from "./Icons";
import styles from "./BackLink.module.css";

/**
 * "Zurück" on details pages: one step back in the history when the page was reached inside the app
 * (`location.key !== "default"`), else the list given as `fallback` (the page was opened directly).
 * It is a real link to `fallback`, so "open in new tab" works too.
 */
export function BackLink({ fallback }: { fallback: string }) {
  const navigate = useNavigate();
  const location = useLocation();
  return (
    <Link
      className={styles.back}
      to={fallback}
      onClick={(event) => {
        if (location.key === "default" || event.metaKey || event.ctrlKey || event.shiftKey) {
          return;
        }
        event.preventDefault();
        void navigate(-1);
      }}
    >
      <ArrowLeftIcon size={20} />
      <span>{t("common.back")}</span>
    </Link>
  );
}
