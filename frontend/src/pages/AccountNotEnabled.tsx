import { useAuth } from "../auth/authContext";
import { t } from "../i18n/de";
import { ErrorVersion } from "../shell/VersionLabel";
import styles from "./NotFound.module.css";

/** Shown instead of the whole app for a signed-in account that has no role (FR-015). */
export function AccountNotEnabled() {
  const { client, account } = useAuth();
  return (
    <main className={styles.page}>
      <h1>{t("error.notEnabled.title")}</h1>
      <p>{t("error.notEnabled.body")}</p>
      <ErrorVersion />
      <button
        type="button"
        tabIndex={0}
        className={`${styles.link} ${styles.button}`}
        onClick={() => void client.logoutRedirect({ account })}
      >
        {t("auth.signOut")}
      </button>
    </main>
  );
}
