import { useEffect, useState } from "react";
import { Outlet } from "react-router";
import { useAuth } from "../auth/authContext";
import { t } from "../i18n/de";
import { useSession } from "../session/useSession";
import { Header } from "./Header";
import { SectionLinks, useSectionLinks } from "./SectionLinks";
import { Sidebar } from "./Sidebar";
import { useRouteTitle } from "./useRouteTitle";
import styles from "./AppShell.module.css";

const MAIN_ID = "main-content";

/** Sets `document.title` to "{Section} – KILIAN" from the deepest matched route's `handle.title`. */
function useDocumentTitle() {
  const title = useRouteTitle();
  useEffect(() => {
    document.title = title ? `${title} – KILIAN` : "KILIAN";
  }, [title]);
}

/** Header, sidebar and `<main>` around the routed section; reused by every section. */
export function AppShell() {
  const { client, account } = useAuth();
  const { user } = useSession();
  const [buttonContainer, setButtonContainer] = useState<HTMLElement | null>(null);
  const links = useSectionLinks();
  useDocumentTitle();

  return (
    <div className={styles.shell}>
      <a className={styles.skip} href={`#${MAIN_ID}`}>
        {t("skip.toContent")}
      </a>
      <Header
        displayName={user.displayName}
        onSignOut={() => void client.logoutRedirect({ account })}
        sidebarButtonRef={setButtonContainer}
      />
      <div className={styles.body}>
        <Sidebar buttonContainer={buttonContainer}>
          {links.length > 0 &&
            ((onNavigate: () => void) => <SectionLinks links={links} onNavigate={onNavigate} />)}
        </Sidebar>
        <main id={MAIN_ID} tabIndex={-1} className={styles.main}>
          <Outlet />
        </main>
      </div>
    </div>
  );
}
