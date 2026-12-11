import { Navigate, useLocation, useParams, type RouteObject } from "react-router";
import { t } from "./i18n/de";
import { NotFound } from "./pages/NotFound";
import { AdminPage } from "./sections/admin/AdminPage";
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
import { CustomerPlaceholderPage } from "./sections/customers/CustomerPlaceholderPage";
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

/** `handle.title` feeds the document title "{Section} – KILIAN" (see AppShell). */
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
        path: "/drucker/:id",
        element: (
          <RequirePermission permission="printers.view">
            <PrinterPage />
          </RequirePermission>
        ),
        // The page replaces this with "{printer name} – KILIAN" once the printer is loaded.
        handle: { title: t("printers.title") },
      },
      {
        path: "/kassa",
        element: (
          <RequirePermission permission="sections.pos.view">
            <RegisterSelectionPage />
          </RequirePermission>
        ),
        handle: { title: t("pos.select.title") },
      },
      {
        path: "/kassa/:id",
        element: (
          <RequirePermission permission="pos.sell">
            <SalePage />
          </RequirePermission>
        ),
        // The register's name is shown by the page itself; the tab title stays "Kassa – KILIAN".
        handle: { title: t("pos.select.title") },
      },
      { path: "/kassa/:id/uebersicht", element: <RedirectToDayScreen /> },
      {
        path: "/kassa/:id/buchungen/:transactionId",
        element: (
          <RequirePermission permission="pos.sell">
            <TransactionDetailsPage />
          </RequirePermission>
        ),
        // The page sets "Verkauf {Nr} – KILIAN" (or Storno, Einlage, Entnahme) once the transaction is loaded.
        handle: { title: t("pos.select.title") },
      },
      {
        path: "/kassa/:id/tagesabschluesse",
        element: (
          <RequirePermission permission="pos.sell">
            <DayClosingsPage />
          </RequirePermission>
        ),
        // The page sets "Tagesabschlüsse {Kassa} – KILIAN" once the register is known.
        handle: { title: t("nav.pos.closings") },
      },
      {
        path: "/kassa/:id/tagesabschluss",
        element: (
          <RequirePermission permission="pos.sell">
            <DayClosingPage />
          </RequirePermission>
        ),
        // The page sets "Tagesabschluss {Kassa} – KILIAN" once the register is known.
        handle: { title: t("nav.pos.closing") },
      },
      {
        path: "/artikel",
        element: (
          <RequirePermission permission="articles.view">
            <ArticleListPage />
          </RequirePermission>
        ),
        handle: { title: t("articles.list.title") },
      },
      {
        path: "/artikel/neu",
        element: (
          <RequirePermission permission="articles.edit">
            <ArticleFormPage />
          </RequirePermission>
        ),
        handle: { title: t("articles.new.title") },
      },
      {
        path: "/artikel/:id",
        element: (
          <RequirePermission permission="articles.view">
            <ArticleDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{name} – KILIAN" once the article is loaded.
        handle: { title: t("articles.details.title") },
      },
      {
        path: "/artikel/:id/bearbeiten",
        element: (
          <RequirePermission permission="articles.edit">
            <ArticleFormPage />
          </RequirePermission>
        ),
        // The page replaces this with "{name} bearbeiten" once the article is loaded.
        handle: { title: t("articles.edit.title") },
      },
      {
        path: "/artikel/suche",
        element: (
          <RequirePermission permission="articles.view">
            <ArticleSearchPage />
          </RequirePermission>
        ),
        handle: { title: t("articles.search.title") },
      },
      {
        path: "/kunden",
        element: (
          <RequirePermission permission="customers.view">
            <CustomerListPage />
          </RequirePermission>
        ),
        handle: { title: t("customers.list.title") },
      },
      {
        path: "/kunden/neu",
        element: (
          <RequirePermission permission="customers.edit">
            <CustomerFormPage />
          </RequirePermission>
        ),
        handle: { title: t("customers.new.title") },
      },
      {
        path: "/kunden/:id",
        element: (
          <RequirePermission permission="customers.view">
            <CustomerDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{Nachname} {Vorname} – KILIAN" once the customer is loaded.
        handle: { title: t("customers.details.loadingTitle") },
      },
      {
        path: "/kunden/:id/bearbeiten",
        element: (
          <RequirePermission permission="customers.edit">
            <CustomerFormPage />
          </RequirePermission>
        ),
        // The page replaces this with "{Nachname} {Vorname} bearbeiten – KILIAN" once the customer is loaded.
        handle: { title: t("customers.edit.loadingTitle") },
      },
      {
        path: "/admin/rabattstufen",
        element: (
          <RequirePermission permission="discountLevels.manage">
            <DiscountLevelsPage />
          </RequirePermission>
        ),
        handle: { title: t("discountLevels.list.title") },
      },
      {
        path: "/admin/rabattstufen/:id",
        element: (
          <RequirePermission permission="discountLevels.manage">
            <DiscountLevelDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{Name} – KILIAN" once the level is loaded.
        handle: { title: t("discountLevels.details.title") },
      },
      {
        path: "/admin/kunden-aufbewahrung",
        element: (
          <RequirePermission permission="customers.manage">
            <CustomerPlaceholderPage titleKey="customers.retention.title" />
          </RequirePermission>
        ),
        handle: { title: t("customers.retention.title") },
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
        path: "/admin/konten",
        element: (
          <RequirePermission permission="proceedsAccounts.manage">
            <ProceedsAccountsPage />
          </RequirePermission>
        ),
        handle: { title: t("proceedsAccounts.title") },
      },
      {
        path: "/admin/konten/:id",
        element: (
          <RequirePermission permission="proceedsAccounts.manage">
            <ProceedsAccountDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the item's name once it is loaded.
        handle: { title: t("proceedsAccounts.details.title") },
      },
      // The former "Erlöskonten" addresses: replaced by the same address under /admin/konten.
      { path: "/admin/erloeskonten", element: <Navigate to="/admin/konten" replace /> },
      { path: "/admin/erloeskonten/:id", element: <RedirectToAccount /> },
      {
        path: "/admin/drucker",
        element: (
          <RequirePermission permission="printers.manage">
            <PrintersPage />
          </RequirePermission>
        ),
        handle: { title: t("printers.title") },
      },
      {
        path: "/admin/drucker/:id",
        element: (
          <RequirePermission permission="printers.manage">
            <PrinterDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{printer name} – KILIAN" once the printer is loaded.
        handle: { title: t("printers.title") },
      },
      {
        path: "/admin/kassen",
        element: (
          <RequirePermission permission="registers.manage">
            <RegistersPage />
          </RequirePermission>
        ),
        handle: { title: t("registers.title") },
      },
      {
        path: "/admin/kassen/:id",
        element: (
          <RequirePermission permission="registers.manage">
            <RegisterDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the register's name once it is loaded.
        handle: { title: t("registers.details.title") },
      },
      {
        path: "/admin/kartenterminals",
        element: (
          <RequirePermission permission="cardTerminals.manage">
            <CardTerminalsPage />
          </RequirePermission>
        ),
        handle: { title: t("cardTerminals.title") },
      },
      {
        path: "/admin/kartenterminals/:id",
        element: (
          <RequirePermission permission="cardTerminals.manage">
            <CardTerminalDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with "{terminal name} – KILIAN" once the terminal is loaded.
        handle: { title: t("cardTerminals.title") },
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
      {
        path: "/start/lieferung",
        element: (
          <RequirePermission permission="stockMovements.edit">
            <MovementEditorPage />
          </RequirePermission>
        ),
        handle: { title: t("stock.delivery.title") },
      },
      {
        path: "/start/umlagern",
        element: (
          <RequirePermission permission="stockMovements.edit">
            <MovementEditorPage />
          </RequirePermission>
        ),
        handle: { title: t("stock.transfer.title") },
      },
      {
        path: "/start/korrektur",
        element: (
          <RequirePermission permission="stockMovements.edit">
            <MovementEditorPage />
          </RequirePermission>
        ),
        handle: { title: t("stock.correction.title") },
      },
      {
        path: "/start/lagerbewegungen",
        element: (
          <RequirePermission permission="stockMovements.view">
            <MovementListPage />
          </RequirePermission>
        ),
        handle: { title: t("stock.movements.title") },
      },
      {
        path: "/start/lagerbewegungen/:id",
        element: (
          <RequirePermission permission="stockMovements.view">
            <MovementEditorPage />
          </RequirePermission>
        ),
        // The page replaces this with "{Typ} vom {Datum}, {Uhrzeit}" once the movement is loaded.
        handle: { title: t("stock.movement.title") },
      },
      {
        path: "/admin/lagerorte",
        element: (
          <RequirePermission permission="stockLocations.manage">
            <StockLocationsPage />
          </RequirePermission>
        ),
        handle: { title: t("stockLocations.title") },
      },
      {
        path: "/admin/lagerorte/:id",
        element: (
          <RequirePermission permission="stockLocations.manage">
            <StockLocationDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the item's name once it is loaded.
        handle: { title: t("stockLocations.details.title") },
      },
      {
        path: "/admin/bewegungsgruende",
        element: (
          <RequirePermission permission="movementReasons.manage">
            <MovementReasonsPage />
          </RequirePermission>
        ),
        handle: { title: t("movementReasons.title") },
      },
      {
        path: "/admin/bewegungsgruende/:id",
        element: (
          <RequirePermission permission="movementReasons.manage">
            <MovementReasonDetailsPage />
          </RequirePermission>
        ),
        // The page replaces this with the item's name once it is loaded.
        handle: { title: t("movementReasons.details.title") },
      },
      {
        path: "/inventur",
        element: (
          <RequirePermission permission="inventory.view">
            <InventoryRunListPage />
          </RequirePermission>
        ),
        handle: { title: t("inventory.list.title") },
      },
      {
        path: "/inventur/:id",
        element: (
          <RequirePermission permission="inventory.view">
            <InventoryCapturePage />
          </RequirePermission>
        ),
        // The page replaces this with "{Inventur} – KILIAN" once the run is loaded.
        handle: { title: t("inventory.capture.title") },
      },
      {
        path: "/inventur/:id/auswertung",
        element: (
          <RequirePermission permission="inventory.view">
            <InventoryEvaluationPage />
          </RequirePermission>
        ),
        // The page replaces this with "Auswertung {Inventur} – KILIAN" once the run is loaded.
        handle: { title: t("inventory.evaluation.title") },
      },
      { path: "*", element: <NotFound />, handle: { title: t("error.notFound.title") } },
    ],
  },
];
