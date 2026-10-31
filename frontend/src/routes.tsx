import { Navigate, type RouteObject } from "react-router";
import { t } from "./i18n/de";
import { NotFound } from "./pages/NotFound";
import { AdminPage } from "./sections/admin/AdminPage";
import CategoriesPage from "./sections/admin/categories/CategoriesPage";
import CategoryDetailsPage from "./sections/admin/categories/CategoryDetailsPage";
import ProceedsAccountDetailsPage from "./sections/admin/proceedsAccounts/ProceedsAccountDetailsPage";
import ProceedsAccountsPage from "./sections/admin/proceedsAccounts/ProceedsAccountsPage";
import TaxRateDetailsPage from "./sections/admin/taxRates/TaxRateDetailsPage";
import TaxRatesPage from "./sections/admin/taxRates/TaxRatesPage";
import VendorDetailsPage from "./sections/admin/vendors/VendorDetailsPage";
import VendorsPage from "./sections/admin/vendors/VendorsPage";
import { ArticleDetailsPage } from "./sections/articles/ArticleDetailsPage";
import { ArticleFormPage } from "./sections/articles/ArticleFormPage";
import { ArticleListPage } from "./sections/articles/ArticleListPage";
import { ArticleSearchPage } from "./sections/articles/ArticleSearchPage";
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
            <Navigate to="/artikelverwaltung/artikel" replace />
          </RequirePermission>
        ),
        handle: { title: t("nav.articles") },
      },
      {
        path: "/artikelverwaltung/artikel",
        element: (
          <RequirePermission permission="articles.view">
            <ArticleListPage />
          </RequirePermission>
        ),
        handle: { title: t("articles.list.title") },
      },
      {
        path: "/artikelverwaltung/artikel/neu",
        element: (
          <RequirePermission permission="articles.edit">
            <ArticleFormPage />
          </RequirePermission>
        ),
        handle: { title: t("articles.new.title") },
      },
      {
        path: "/artikelverwaltung/artikel/:id",
        element: (
          <RequirePermission permission="articles.view">
            <ArticleDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{name} – KILIAN" once the article is loaded.
        handle: { title: t("articles.details.title") },
      },
      {
        path: "/artikelverwaltung/artikel/:id/bearbeiten",
        element: (
          <RequirePermission permission="articles.edit">
            <ArticleFormPage />
          </RequirePermission>
        ),
        // The page replaces this with "{name} bearbeiten" once the article is loaded.
        handle: { title: t("articles.edit.title") },
      },
      {
        path: "/artikelverwaltung/suche",
        element: (
          <RequirePermission permission="articles.view">
            <ArticleSearchPage />
          </RequirePermission>
        ),
        handle: { title: t("articles.search.title") },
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
      {
        path: "/admin/lieferanten",
        element: (
          <RequirePermission permission="vendors.manage">
            <VendorsPage />
          </RequirePermission>
        ),
        handle: { title: t("vendors.title") },
      },
      {
        path: "/admin/lieferanten/:id",
        element: (
          <RequirePermission permission="vendors.manage">
            <VendorDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{vendor name} – KILIAN" once the vendor is loaded.
        handle: { title: t("vendors.details.title") },
      },
      {
        path: "/admin/steuersaetze",
        element: (
          <RequirePermission permission="taxRates.manage">
            <TaxRatesPage />
          </RequirePermission>
        ),
        handle: { title: t("taxRates.title") },
      },
      {
        path: "/admin/steuersaetze/:id",
        element: (
          <RequirePermission permission="taxRates.manage">
            <TaxRateDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the item's name once it is loaded.
        handle: { title: t("taxRates.details.title") },
      },
      {
        path: "/admin/erloeskonten",
        element: (
          <RequirePermission permission="proceedsAccounts.manage">
            <ProceedsAccountsPage />
          </RequirePermission>
        ),
        handle: { title: t("proceedsAccounts.title") },
      },
      {
        path: "/admin/erloeskonten/:id",
        element: (
          <RequirePermission permission="proceedsAccounts.manage">
            <ProceedsAccountDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the item's name once it is loaded.
        handle: { title: t("proceedsAccounts.details.title") },
      },
      {
        path: "/admin/kategorien",
        element: (
          <RequirePermission permission="categories.manage">
            <CategoriesPage />
          </RequirePermission>
        ),
        handle: { title: t("categories.title") },
      },
      {
        path: "/admin/kategorien/:id",
        element: (
          <RequirePermission permission="categories.manage">
            <CategoryDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the item's name once it is loaded.
        handle: { title: t("categories.details.title") },
      },
      { path: "*", element: <NotFound />, handle: { title: t("error.notFound.title") } },
    ],
  },
];
