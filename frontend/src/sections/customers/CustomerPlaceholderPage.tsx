import { t, type MessageKey } from "../../i18n/de";

/** Stand-in for the customer pages until their phase is built; the route title comes from `handle.title`. */
export function CustomerPlaceholderPage({ titleKey }: { titleKey: MessageKey }) {
  return <h1>{t(titleKey)}</h1>;
}
