import { Link } from "react-router";
import { t } from "../i18n/de";
import { Logo } from "./Logo";
import { MainNav } from "./MainNav";
import { PhoneMenu } from "./PhoneMenu";
import { UserMenu } from "./UserMenu";
import { useIsPhone } from "./useIsPhone";
import { useRouteTitle } from "./useRouteTitle";
import styles from "./Header.module.css";

interface HeaderProps {
  displayName: string;
  onSignOut: () => void;
}

/**
 * Desktop: logo · navigation · user menu. Phone: icon · current section name · burger (the burger
 * menu holds the navigation, the active section's sub-entries and the user menu).
 */
export function Header({ displayName, onSignOut }: HeaderProps) {
  const phone = useIsPhone();
  const section = useRouteTitle();
  return (
    <header className={styles.header}>
      <div className={styles.brand}>
        <Link to="/start" aria-label={t("nav.start")}>
          <Logo />
        </Link>
      </div>
      {phone ? (
        <>
          <span className={styles.section}>{section}</span>
          <PhoneMenu displayName={displayName} onSignOut={onSignOut} />
        </>
      ) : (
        <>
          <MainNav />
          <UserMenu displayName={displayName} onSignOut={onSignOut} />
        </>
      )}
    </header>
  );
}
