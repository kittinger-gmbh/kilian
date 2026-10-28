import { useAuth } from "../auth/authContext";
import { t } from "../i18n/de";
import { VersionInfo } from "../shell/VersionInfo";
import styles from "./NotFound.module.css";

/** Shown instead of the whole app for a signed-in account that has no role (FR-015). */
export function AccountNotEnabled() {
  const { client, account } = useAuth();
  return (
    <main className={styles.page}>
      <h1>{t("error.notEnabled.title")}</h1>
      <p>{t("error.notEnabled.body")}</p>
      <button
        type="button"
        className={`${styles.link} ${styles.button}`}
        onClick={() => void client.logoutRedirect({ account })}
      >
        {t("auth.signOut")}
      </button>
      <VersionInfo variant="page" />
    </main>
  );
}
