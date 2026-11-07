import type { ComponentType } from "react";
import type { MessageKey } from "../i18n/de";
import { ClipboardCheckIcon } from "../components/Icons";
import type { Permission } from "../session/hasPermission";

export interface SectionLink {
  path: string;
  label: MessageKey;
  requiredPermission: Permission;
}

export interface Section {
  path: string;
  label: MessageKey;
  requiredPermission: Permission;
  /** Decorative icon shown before the label in the header and the phone menu. */
  icon?: ComponentType<{ size?: number }>;
  /** Links shown in the section's sidebar ("Aktionen"). */
  links?: readonly SectionLink[];
}

/** The Section table of data-model.md; the order is the order in the header. */
export const sections: readonly Section[] = [
  {
    path: "/start",
    label: "nav.start",
    requiredPermission: "sections.start.view",
    links: [
      {
        path: "/start/lieferung",
        label: "nav.start.delivery",
        requiredPermission: "stockMovements.edit",
      },
      {
        path: "/start/umlagern",
        label: "nav.start.transfer",
        requiredPermission: "stockMovements.edit",
      },
      {
        path: "/start/korrektur",
        label: "nav.start.correction",
        requiredPermission: "stockMovements.edit",
      },
      {
        path: "/start/lagerbewegungen",
        label: "nav.start.movements",
        requiredPermission: "stockMovements.view",
      },
    ],
  },
  {
    path: "/artikelverwaltung",
    label: "nav.articles",
    requiredPermission: "sections.articles.view",
    links: [
      {
        path: "/artikelverwaltung/artikel",
        label: "nav.articles.list",
        requiredPermission: "articles.view",
      },
      {
        path: "/artikelverwaltung/artikel/neu",
        label: "nav.articles.new",
        requiredPermission: "articles.edit",
      },
      {
        path: "/artikelverwaltung/suche",
        label: "nav.articles.search",
        requiredPermission: "articles.view",
      },
    ],
  },
  {
    path: "/inventur",
    label: "nav.inventory",
    requiredPermission: "sections.inventory.view",
    icon: ClipboardCheckIcon,
    links: [
      {
        path: "/inventur",
        label: "nav.inventory.list",
        requiredPermission: "inventory.view",
      },
    ],
  },
  {
    path: "/admin",
    label: "nav.admin",
    requiredPermission: "sections.admin.view",
    links: [
      {
        path: "/admin/lieferanten",
        label: "nav.admin.vendors",
        requiredPermission: "vendors.manage",
      },
      {
        path: "/admin/steuersaetze",
        label: "nav.admin.taxRates",
        requiredPermission: "taxRates.manage",
      },
      {
        path: "/admin/erloeskonten",
        label: "nav.admin.proceedsAccounts",
        requiredPermission: "proceedsAccounts.manage",
      },
      {
        path: "/admin/kategorien",
        label: "nav.admin.categories",
        requiredPermission: "categories.manage",
      },
      {
        path: "/admin/lagerorte",
        label: "nav.admin.stockLocations",
        requiredPermission: "stockLocations.manage",
      },
      {
        path: "/admin/bewegungsgruende",
        label: "nav.admin.movementReasons",
        requiredPermission: "movementReasons.manage",
      },
    ],
  },
];
