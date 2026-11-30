import { t } from "../i18n/de";
import styles from "./UserMenu.module.css";

interface UserMenuProps {
  displayName: string;
  onSignOut: () => void;
  /** "inline" is the desktop header row; "stacked" is the column at the bottom of the phone menu. */
  variant?: "inline" | "stacked";
}

/** Always shows who is signed in and the "Abmelden" button. */
export function UserMenu({ displayName, onSignOut, variant = "inline" }: UserMenuProps) {
  return (
    <div className={`${styles.menu} ${variant === "stacked" ? styles.stacked : ""}`}>
      <span className={styles.name}>{t("user.signedInAs", { name: displayName })}</span>
      <button type="button" tabIndex={0} className={styles.signOut} onClick={onSignOut}>
        {t("auth.signOut")}
      </button>
    </div>
  );
}
