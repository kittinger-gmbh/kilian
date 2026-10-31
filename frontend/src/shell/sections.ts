import type { MessageKey } from "../i18n/de";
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
  /** Links shown in the section's sidebar ("Aktionen"). */
  links?: readonly SectionLink[];
}

/** The Section table of data-model.md; the order is the order in the header. */
export const sections: readonly Section[] = [
  { path: "/start", label: "nav.start", requiredPermission: "sections.start.view" },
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
    ],
  },
];
