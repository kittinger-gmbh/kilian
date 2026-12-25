import type { ReactNode } from "react";
import {
  BookIcon,
  BookmarkIcon,
  BuildingIcon,
  CashRegisterIcon,
  CreditCardIcon,
  ListIcon,
  MapPinIcon,
  PercentIcon,
  PrinterIcon,
  TagIcon,
  TruckIcon,
} from "../components/Icons";
import type { MessageKey } from "../i18n/de";
import type { Permission } from "../session/hasPermission";

/** Index tile of an admin page: icon and the list endpoint whose items are counted. */
export interface AppRouteTile {
  icon: ReactNode;
  /** List endpoint whose active items are counted. */
  api: string;
  /** Every item counts (items without `isActive`), with its own count text. */
  countAllTextKey?: MessageKey;
}

/**
 * One guarded page. The single source for the route table (`routes.tsx`), the sidebar links
 * (`shell/sections.ts`) and the admin tiles (`AdminPage`). Array order is the nav and tile order.
 */
export interface AppRoute {
  path: string;
  permission: Permission;
  /** Document title "{title} – KILIAN" until the page sets its own (see AppShell). */
  title: MessageKey;
  /** Sidebar link of the section whose path is `section`. */
  nav?: { section: string; label: MessageKey };
  /** Tile on the admin index; requires `nav`, whose label is the tile title. */
  tile?: AppRouteTile;
}

export const appRoutes: readonly AppRoute[] = [
  { path: "/start", permission: "sections.start.view", title: "nav.start" },
  // The page replaces this with "{printer name} – KILIAN" once the printer is loaded.
  { path: "/drucker/:id", permission: "printers.view", title: "printers.title" },
  { path: "/kassa", permission: "sections.pos.view", title: "pos.select.title" },
  // The register's name is shown by the page itself; the tab title stays "Kassa – KILIAN".
  {
    path: "/kassa/:id",
    permission: "pos.sell",
    title: "pos.select.title",
    nav: { section: "/kassa", label: "nav.pos.sale" },
  },
  // The page sets "Verkauf {Nr} – KILIAN" (or Storno, Einlage, Entnahme) once the transaction is loaded.
  {
    path: "/kassa/:id/buchungen/:transactionId",
    permission: "pos.sell",
    title: "pos.select.title",
  },
  // The page sets "Tagesabschlüsse {Kassa} – KILIAN" once the register is known.
  {
    path: "/kassa/:id/tagesabschluesse",
    permission: "pos.sell",
    title: "nav.pos.closings",
    nav: { section: "/kassa", label: "nav.pos.closings" },
  },
  // The page sets "Tagesabschluss {Kassa} – KILIAN" once the register is known.
  {
    path: "/kassa/:id/tagesabschluss",
    permission: "pos.sell",
    title: "nav.pos.closing",
    nav: { section: "/kassa", label: "nav.pos.closing" },
  },
  {
    path: "/artikel",
    permission: "articles.view",
    title: "articles.list.title",
    nav: { section: "/artikel", label: "nav.articles.list" },
  },
  {
    path: "/artikel/neu",
    permission: "articles.edit",
    title: "articles.new.title",
    nav: { section: "/artikel", label: "nav.articles.new" },
  },
  // The page replaces this with "{name} – KILIAN" once the article is loaded.
  { path: "/artikel/:id", permission: "articles.view", title: "articles.details.title" },
  // The page replaces this with "{name} bearbeiten" once the article is loaded.
  { path: "/artikel/:id/bearbeiten", permission: "articles.edit", title: "articles.edit.title" },
  {
    path: "/artikel/suche",
    permission: "articles.view",
    title: "articles.search.title",
    nav: { section: "/artikel", label: "nav.articles.search" },
  },
  {
    path: "/kunden",
    permission: "customers.view",
    title: "customers.list.title",
    nav: { section: "/kunden", label: "nav.customers.list" },
  },
  {
    path: "/kunden/neu",
    permission: "customers.edit",
    title: "customers.new.title",
    nav: { section: "/kunden", label: "nav.customers.new" },
  },
  // The page replaces this with "{Nachname} {Vorname} – KILIAN" once the customer is loaded.
  { path: "/kunden/:id", permission: "customers.view", title: "customers.details.loadingTitle" },
  // The page replaces this with "{Nachname} {Vorname} bearbeiten – KILIAN" once the customer is loaded.
  {
    path: "/kunden/:id/bearbeiten",
    permission: "customers.edit",
    title: "customers.edit.loadingTitle",
  },
  { path: "/admin", permission: "sections.admin.view", title: "nav.admin" },
  // The page sets "Firmendaten – KILIAN" itself. The tile's count line is the completeness of the data (CompanyTile in AdminPage).
  {
    path: "/admin/firmendaten",
    permission: "companyProfile.manage",
    title: "company.title",
    nav: { section: "/admin", label: "nav.admin.company" },
    tile: { icon: <BuildingIcon size={32} />, api: "" },
  },
  {
    path: "/admin/lieferanten",
    permission: "vendors.manage",
    title: "vendors.title",
    nav: { section: "/admin", label: "nav.admin.vendors" },
    tile: { icon: <TruckIcon size={32} />, api: "/api/vendors" },
  },
  // The page replaces this with "{vendor name} – KILIAN" once the vendor is loaded.
  { path: "/admin/lieferanten/:id", permission: "vendors.manage", title: "vendors.details.title" },
  {
    path: "/admin/steuersaetze",
    permission: "taxRates.manage",
    title: "taxRates.title",
    nav: { section: "/admin", label: "nav.admin.taxRates" },
    tile: { icon: <PercentIcon size={32} />, api: "/api/tax-rates" },
  },
  // The page replaces this with the item's name once it is loaded.
  {
    path: "/admin/steuersaetze/:id",
    permission: "taxRates.manage",
    title: "taxRates.details.title",
  },
  {
    path: "/admin/konten",
    permission: "proceedsAccounts.manage",
    title: "proceedsAccounts.title",
    nav: { section: "/admin", label: "nav.admin.accounts" },
    tile: { icon: <BookIcon size={32} />, api: "/api/proceeds-accounts" },
  },
  // The page replaces this with the item's name once it is loaded.
  {
    path: "/admin/konten/:id",
    permission: "proceedsAccounts.manage",
    title: "proceedsAccounts.details.title",
  },
  {
    path: "/admin/kassen",
    permission: "registers.manage",
    title: "registers.title",
    nav: { section: "/admin", label: "nav.admin.registers" },
    tile: { icon: <CashRegisterIcon size={32} />, api: "/api/registers" },
  },
  // The page replaces this with the register's name once it is loaded.
  { path: "/admin/kassen/:id", permission: "registers.manage", title: "registers.details.title" },
  // The tab sets "Fiskalisierung {Kassa} – KILIAN" once the register is loaded.
  {
    path: "/admin/kassen/:id/fiskalisierung",
    permission: "fiscal.manage",
    title: "registers.tab.fiscal",
  },
  {
    path: "/admin/kartenterminals",
    permission: "cardTerminals.manage",
    title: "cardTerminals.title",
    nav: { section: "/admin", label: "nav.admin.cardTerminals" },
    tile: { icon: <CreditCardIcon size={32} />, api: "/api/card-terminals" },
  },
  // The page replaces this with "{terminal name} – KILIAN" once the terminal is loaded.
  {
    path: "/admin/kartenterminals/:id",
    permission: "cardTerminals.manage",
    title: "cardTerminals.title",
  },
  {
    path: "/admin/kategorien",
    permission: "categories.manage",
    title: "categories.title",
    nav: { section: "/admin", label: "nav.admin.categories" },
    tile: { icon: <TagIcon size={32} />, api: "/api/categories" },
  },
  // The page replaces this with the item's name once it is loaded.
  {
    path: "/admin/kategorien/:id",
    permission: "categories.manage",
    title: "categories.details.title",
  },
  {
    path: "/admin/lagerorte",
    permission: "stockLocations.manage",
    title: "stockLocations.title",
    nav: { section: "/admin", label: "nav.admin.stockLocations" },
    tile: { icon: <MapPinIcon size={32} />, api: "/api/stock-locations" },
  },
  // The page replaces this with the item's name once it is loaded.
  {
    path: "/admin/lagerorte/:id",
    permission: "stockLocations.manage",
    title: "stockLocations.details.title",
  },
  {
    path: "/admin/bewegungsgruende",
    permission: "movementReasons.manage",
    title: "movementReasons.title",
    nav: { section: "/admin", label: "nav.admin.movementReasons" },
    tile: { icon: <BookmarkIcon size={32} />, api: "/api/movement-reasons" },
  },
  // The page replaces this with the item's name once it is loaded.
  {
    path: "/admin/bewegungsgruende/:id",
    permission: "movementReasons.manage",
    title: "movementReasons.details.title",
  },
  {
    path: "/admin/drucker",
    permission: "printers.manage",
    title: "printers.title",
    nav: { section: "/admin", label: "printers.title" },
    tile: {
      icon: <PrinterIcon size={32} />,
      api: "/api/printers",
      countAllTextKey: "printers.tile.count",
    },
  },
  // The page replaces this with "{printer name} – KILIAN" once the printer is loaded.
  { path: "/admin/drucker/:id", permission: "printers.manage", title: "printers.title" },
  {
    path: "/admin/rabattstufen",
    permission: "discountLevels.manage",
    title: "discountLevels.list.title",
    nav: { section: "/admin", label: "nav.admin.discountLevels" },
    tile: {
      icon: <PercentIcon size={32} />,
      api: "/api/discount-levels",
      countAllTextKey: "discountLevels.tileCount",
    },
  },
  // The page replaces this with "{Name} – KILIAN" once the level is loaded.
  {
    path: "/admin/rabattstufen/:id",
    permission: "discountLevels.manage",
    title: "discountLevels.details.title",
  },
  {
    path: "/admin/kunden-aufbewahrung",
    permission: "customers.manage",
    title: "customers.retention.title",
    nav: { section: "/admin", label: "nav.admin.customerRetention" },
    tile: {
      icon: <ListIcon size={32} />,
      api: "/api/customers/retention-due",
      countAllTextKey: "customers.retention.tileCount",
    },
  },
  {
    path: "/start/lieferung",
    permission: "stockMovements.edit",
    title: "stock.delivery.title",
    nav: { section: "/start", label: "nav.start.delivery" },
  },
  {
    path: "/start/umlagern",
    permission: "stockMovements.edit",
    title: "stock.transfer.title",
    nav: { section: "/start", label: "nav.start.transfer" },
  },
  {
    path: "/start/korrektur",
    permission: "stockMovements.edit",
    title: "stock.correction.title",
    nav: { section: "/start", label: "nav.start.correction" },
  },
  {
    path: "/start/lagerbewegungen",
    permission: "stockMovements.view",
    title: "stock.movements.title",
    nav: { section: "/start", label: "nav.start.movements" },
  },
  // The page replaces this with "{Typ} vom {Datum}, {Uhrzeit}" once the movement is loaded.
  {
    path: "/start/lagerbewegungen/:id",
    permission: "stockMovements.view",
    title: "stock.movement.title",
  },
  {
    path: "/inventur",
    permission: "inventory.view",
    title: "inventory.list.title",
    nav: { section: "/inventur", label: "nav.inventory.list" },
  },
  // The page replaces this with "{Inventur} – KILIAN" once the run is loaded.
  { path: "/inventur/:id", permission: "inventory.view", title: "inventory.capture.title" },
  // The page replaces this with "Auswertung {Inventur} – KILIAN" once the run is loaded.
  {
    path: "/inventur/:id/auswertung",
    permission: "inventory.view",
    title: "inventory.evaluation.title",
  },
];
