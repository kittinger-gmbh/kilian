import type { MessageKey } from "../i18n/de";
import { appRoutes } from "../app/appRoutes";
import type { Permission } from "../session/hasPermission";

export interface SectionLink {
  path: string;
  label: MessageKey;
  requiredPermission: Permission;
  /** Router state handed to the target. */
  state?: unknown;
}

export interface Section {
  path: string;
  label: MessageKey;
  requiredPermission: Permission;
  /** Links shown in the section's sidebar ("Aktionen"). */
  links?: readonly SectionLink[];
}

/** Sidebar links of the section at `sectionPath`, in registry order. */
function linksOf(sectionPath: string): SectionLink[] {
  return appRoutes.flatMap((route) =>
    route.nav?.section === sectionPath
      ? [{ path: route.path, label: route.nav.label, requiredPermission: route.permission }]
      : [],
  );
}

/** The Section table of data-model.md; the order is the order in the header. */
export const sections: readonly Section[] = [
  {
    path: "/start",
    label: "nav.start",
    requiredPermission: "sections.start.view",
    links: linksOf("/start"),
  },
  // The links of "/kassa" are shown only inside a register (`/kassa/:id`); `:id` is filled in by `useSectionLinks`.
  {
    path: "/kassa",
    label: "nav.pos",
    requiredPermission: "sections.pos.view",
    links: linksOf("/kassa"),
  },
  {
    path: "/artikel",
    label: "nav.articles",
    requiredPermission: "sections.articles.view",
    links: linksOf("/artikel"),
  },
  {
    path: "/kunden",
    label: "nav.customers",
    requiredPermission: "sections.customers.view",
    links: linksOf("/kunden"),
  },
  {
    path: "/inventur",
    label: "nav.inventory",
    requiredPermission: "sections.inventory.view",
    links: linksOf("/inventur"),
  },
  {
    path: "/admin",
    label: "nav.admin",
    requiredPermission: "sections.admin.view",
    links: linksOf("/admin"),
  },
];
