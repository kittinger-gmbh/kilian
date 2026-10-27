import type { MessageKey } from "../i18n/de";
import type { Permission } from "../session/hasPermission";

export interface Section {
  path: string;
  label: MessageKey;
  requiredPermission: Permission;
}

/** The Section table of data-model.md; the order is the order in the header. */
export const sections = [
  { path: "/start", label: "nav.start", requiredPermission: "sections.start.view" },
  {
    path: "/artikelverwaltung",
    label: "nav.articles",
    requiredPermission: "sections.articles.view",
  },
  { path: "/admin", label: "nav.admin", requiredPermission: "sections.admin.view" },
] as const satisfies readonly Section[];
