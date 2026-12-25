import type { ReactElement } from "react";
import { Navigate, useLocation, useParams, type RouteObject } from "react-router";
import { appRoutes } from "./app/appRoutes";
import { t } from "./i18n/de";
import { NotFound } from "./pages/NotFound";
import { AdminPage } from "./sections/admin/AdminPage";
import CompanyProfilePage from "./sections/admin/company/CompanyProfilePage";
import CategoriesPage from "./sections/admin/categories/CategoriesPage";
import CategoryDetailsPage from "./sections/admin/categories/CategoryDetailsPage";
import ProceedsAccountDetailsPage from "./sections/admin/proceedsAccounts/ProceedsAccountDetailsPage";
import ProceedsAccountsPage from "./sections/admin/proceedsAccounts/ProceedsAccountsPage";
import CardTerminalDetailsPage from "./sections/admin/cardTerminals/CardTerminalDetailsPage";
import CardTerminalsPage from "./sections/admin/cardTerminals/CardTerminalsPage";
import PrinterDetailsPage from "./sections/admin/printers/PrinterDetailsPage";
import { PrinterPage } from "./sections/printers/PrinterPage";
import PrintersPage from "./sections/admin/printers/PrintersPage";
import RegisterDetailsPage from "./sections/admin/registers/RegisterDetailsPage";
import FiscalTab from "./sections/admin/registers/fiscal/FiscalTab";
import RegistersPage from "./sections/admin/registers/RegistersPage";
import TaxRateDetailsPage from "./sections/admin/taxRates/TaxRateDetailsPage";
import TaxRatesPage from "./sections/admin/taxRates/TaxRatesPage";
import DiscountLevelDetailsPage from "./sections/admin/discountLevels/DiscountLevelDetailsPage";
import DiscountLevelsPage from "./sections/admin/discountLevels/DiscountLevelsPage";
import VendorDetailsPage from "./sections/admin/vendors/VendorDetailsPage";
import VendorsPage from "./sections/admin/vendors/VendorsPage";
import { ArticleDetailsPage } from "./sections/articles/ArticleDetailsPage";
import { ArticleFormPage } from "./sections/articles/ArticleFormPage";
import { ArticleListPage } from "./sections/articles/ArticleListPage";
import { ArticleSearchPage } from "./sections/articles/ArticleSearchPage";
import { RetentionPage } from "./sections/admin/customerRetention/RetentionPage";
import { CustomerDetailsPage } from "./sections/customers/CustomerDetailsPage";
import { CustomerFormPage } from "./sections/customers/CustomerFormPage";
import { CustomerListPage } from "./sections/customers/CustomerListPage";
import { InventoryCapturePage } from "./sections/inventory/InventoryCapturePage";
import { InventoryEvaluationPage } from "./sections/inventory/InventoryEvaluationPage";
import { InventoryRunListPage } from "./sections/inventory/InventoryRunListPage";
import MovementReasonDetailsPage from "./sections/admin/movementReasons/MovementReasonDetailsPage";
import MovementReasonsPage from "./sections/admin/movementReasons/MovementReasonsPage";
import StockLocationDetailsPage from "./sections/admin/stockLocations/StockLocationDetailsPage";
import StockLocationsPage from "./sections/admin/stockLocations/StockLocationsPage";
import { MovementEditorPage } from "./sections/stock/MovementEditorPage";
import { MovementListPage } from "./sections/stock/MovementListPage";
import { DayClosingPage } from "./sections/pos/DayClosingPage";
import { DayClosingsPage } from "./sections/pos/DayClosingsPage";
import { RegisterSelectionPage } from "./sections/pos/RegisterSelectionPage";
import { SalePage } from "./sections/pos/SalePage";
import { TransactionDetailsPage } from "./sections/pos/TransactionDetailsPage";
import { StartPage } from "./sections/start/StartPage";
import { RequirePermission } from "./shell/RequirePermission";
import { RoleGate } from "./shell/RoleGate";

/** Redirects the former register overview (feature 010) to the day screen (feature 014), keeping the day and page. */
function RedirectToDayScreen() {
  const { id = "" } = useParams();
  const { search } = useLocation();
  return <Navigate to={`/kassa/${encodeURIComponent(id)}/tagesabschluss${search}`} replace />;
}

/** Redirects a former "Erlöskonten" item address to the same item under /admin/konten. */
function RedirectToAccount() {
  const { id = "" } = useParams();
  return <Navigate to={`/admin/konten/${encodeURIComponent(id)}`} replace />;
}

/** The page of every registry entry, by path. */
const pages: Record<string, ReactElement> = {
  "/start": <StartPage />,
  "/drucker/:id": <PrinterPage />,
  "/kassa": <RegisterSelectionPage />,
  "/kassa/:id": <SalePage />,
  "/kassa/:id/buchungen/:transactionId": <TransactionDetailsPage />,
  "/kassa/:id/tagesabschluesse": <DayClosingsPage />,
  "/kassa/:id/tagesabschluss": <DayClosingPage />,
  "/artikel": <ArticleListPage />,
  "/artikel/neu": <ArticleFormPage />,
  "/artikel/:id": <ArticleDetailsPage />,
  "/artikel/:id/bearbeiten": <ArticleFormPage />,
  "/artikel/suche": <ArticleSearchPage />,
  "/kunden": <CustomerListPage />,
  "/kunden/neu": <CustomerFormPage />,
  "/kunden/:id": <CustomerDetailsPage />,
  "/kunden/:id/bearbeiten": <CustomerFormPage />,
  "/admin": <AdminPage />,
  "/admin/firmendaten": <CompanyProfilePage />,
  "/admin/lieferanten": <VendorsPage />,
  "/admin/lieferanten/:id": <VendorDetailsPage />,
  "/admin/steuersaetze": <TaxRatesPage />,
  "/admin/steuersaetze/:id": <TaxRateDetailsPage />,
  "/admin/konten": <ProceedsAccountsPage />,
  "/admin/konten/:id": <ProceedsAccountDetailsPage />,
  "/admin/kassen": <RegistersPage />,
  "/admin/kassen/:id": <RegisterDetailsPage />,
  "/admin/kassen/:id/fiskalisierung": <FiscalTab />,
  "/admin/kartenterminals": <CardTerminalsPage />,
  "/admin/kartenterminals/:id": <CardTerminalDetailsPage />,
  "/admin/kategorien": <CategoriesPage />,
  "/admin/kategorien/:id": <CategoryDetailsPage />,
  "/admin/lagerorte": <StockLocationsPage />,
  "/admin/lagerorte/:id": <StockLocationDetailsPage />,
  "/admin/bewegungsgruende": <MovementReasonsPage />,
  "/admin/bewegungsgruende/:id": <MovementReasonDetailsPage />,
  "/admin/drucker": <PrintersPage />,
  "/admin/drucker/:id": <PrinterDetailsPage />,
  "/admin/rabattstufen": <DiscountLevelsPage />,
  "/admin/rabattstufen/:id": <DiscountLevelDetailsPage />,
  "/admin/kunden-aufbewahrung": <RetentionPage />,
  "/start/lieferung": <MovementEditorPage />,
  "/start/umlagern": <MovementEditorPage />,
  "/start/korrektur": <MovementEditorPage />,
  "/start/lagerbewegungen": <MovementListPage />,
  "/start/lagerbewegungen/:id": <MovementEditorPage />,
  "/inventur": <InventoryRunListPage />,
  "/inventur/:id": <InventoryCapturePage />,
  "/inventur/:id/auswertung": <InventoryEvaluationPage />,
};

/** `handle.title` feeds the document title "{Section} – KILIAN" (see AppShell). */
const guardedRoutes: RouteObject[] = appRoutes.map(({ path, permission, title }) => {
  const page = pages[path];
  if (!page) throw new Error(`No page for route ${path}`);
  return {
    path,
    element: <RequirePermission permission={permission}>{page}</RequirePermission>,
    handle: { title: t(title) },
  };
});

export const routes: RouteObject[] = [
  {
    element: <RoleGate />,
    children: [
      { path: "/", element: <Navigate to="/start" replace /> },
      ...guardedRoutes,
      { path: "/kassa/:id/uebersicht", element: <RedirectToDayScreen /> },
      // The former "Erlöskonten" addresses: replaced by the same address under /admin/konten.
      { path: "/admin/erloeskonten", element: <Navigate to="/admin/konten" replace /> },
      { path: "/admin/erloeskonten/:id", element: <RedirectToAccount /> },
      { path: "*", element: <NotFound />, handle: { title: t("error.notFound.title") } },
    ],
  },
];
