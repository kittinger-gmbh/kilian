// German UI texts. Keys and wording follow the "German texts" table in
// specs/001-app-foundation/contracts/ui-routes.md. Placeholders such as {name} or {traceId} are
// filled by t().

export const de = {
  "nav.start": "Start",
  "nav.articles": "Artikelverwaltung",
  "nav.admin": "Admin",
  "nav.label": "Hauptmenü",
  "skip.toContent": "Zum Inhalt springen",
  "sidebar.label": "Aktionen",
  "sidebar.open": "Aktionen anzeigen",
  "sidebar.close": "Aktionen schließen",
  "menu.label": "Menü",
  "menu.open": "Menü öffnen",
  "menu.close": "Menü schließen",
  "user.signedInAs": "Angemeldet als {name}",
  "auth.signOut": "Abmelden",
  "auth.signInAgain": "Erneut anmelden",
  "start.welcome": "Willkommen, {name}!",
  "error.forbidden.title": "Kein Zugriff",
  "error.forbidden.body": "Sie haben keine Berechtigung für diesen Bereich.",
  "error.notFound.title": "Seite nicht gefunden",
  "error.notFound.body": "Die angeforderte Seite existiert nicht.",
  "error.backToStart": "Zur Startseite",
  "error.notEnabled.title": "Konto nicht freigeschaltet",
  "error.notEnabled.body":
    "Ihr Konto ist für KILIAN noch nicht freigeschaltet. Bitte wenden Sie sich an eine Administratorin oder einen Administrator.",
  "error.network.title": "Keine Verbindung",
  "error.network.body":
    "Der Server ist gerade nicht erreichbar. Bitte versuchen Sie es in Kürze erneut.",
  "error.unexpected.title": "Etwas ist schiefgelaufen",
  "error.unexpected.body": "Ein unerwarteter Fehler ist aufgetreten. Fehler-ID: {traceId}",
  "error.retry": "Erneut versuchen",
  "version.short": "Version {version}",
  "version.full": "Version: {version}",
  "session.expired": "Ihre Sitzung ist abgelaufen. Sie werden zur Anmeldung weitergeleitet …",
  loading: "Wird geladen …",
} as const;

export type MessageKey = keyof typeof de;

export type MessageParams = Readonly<Record<string, string | number>>;

/**
 * Returns the German text for `key`, replacing each `{name}` placeholder with the matching value
 * from `params`. A placeholder without a value is left unchanged, so missing data is visible.
 */
export function t(key: MessageKey, params?: MessageParams): string {
  const template: string = de[key];
  if (!params) {
    return template;
  }
  return template.replace(/\{(\w+)\}/g, (match, name: string) =>
    Object.prototype.hasOwnProperty.call(params, name) ? String(params[name]) : match,
  );
}
