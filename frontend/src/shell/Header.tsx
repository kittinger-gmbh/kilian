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
  /** Receives the element the phone sidebar button is portaled into. */
  sidebarButtonRef: (element: HTMLElement | null) => void;
}

/**
 * Desktop: logo · navigation · user menu. Phone: icon · sidebar button · current section name ·
 * burger (the burger menu holds the navigation and the user menu).
 */
export function Header({ displayName, onSignOut, sidebarButtonRef }: HeaderProps) {
  const phone = useIsPhone();
  const section = useRouteTitle();
  return (
    <header className={styles.header}>
      <div className={styles.brand}>
        <Logo />
      </div>
      <div ref={sidebarButtonRef} className={styles.sidebarSlot} />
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
