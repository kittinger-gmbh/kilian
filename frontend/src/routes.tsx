import { Navigate, type RouteObject } from "react-router";
import { t } from "./i18n/de";
import { NotFound } from "./pages/NotFound";
import { AdminPage } from "./sections/admin/AdminPage";
import { ArticlesPage } from "./sections/articles/ArticlesPage";
import { StartPage } from "./sections/start/StartPage";
import { RequirePermission } from "./shell/RequirePermission";
import { RoleGate } from "./shell/RoleGate";

/** `handle.title` feeds the document title "{Section} – KILIAN" (see AppShell). */
export const routes: RouteObject[] = [
  {
    element: <RoleGate />,
    children: [
      { path: "/", element: <Navigate to="/start" replace /> },
      {
        path: "/start",
        element: (
          <RequirePermission permission="sections.start.view">
            <StartPage />
          </RequirePermission>
        ),
        handle: { title: t("nav.start") },
      },
      {
        path: "/artikelverwaltung",
        element: (
          <RequirePermission permission="sections.articles.view">
            <ArticlesPage />
          </RequirePermission>
        ),
        handle: { title: t("nav.articles") },
      },
      {
        path: "/admin",
        element: (
          <RequirePermission permission="sections.admin.view">
            <AdminPage />
          </RequirePermission>
        ),
        handle: { title: t("nav.admin") },
      },
      { path: "*", element: <NotFound />, handle: { title: t("error.notFound.title") } },
    ],
  },
];
