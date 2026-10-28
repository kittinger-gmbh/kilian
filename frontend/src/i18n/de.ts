// German UI texts. Keys and wording follow the "German texts" table in
// specs/001-app-foundation/contracts/ui-routes.md. Placeholders such as {name} or {traceId} are
// filled by t().

export const de = {
  "nav.start": "Start",
  "nav.articles": "Artikelverwaltung",
  "nav.admin": "Admin",
  "nav.admin.vendors": "Lieferanten",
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
  "vendors.title": "Lieferanten",
  "vendors.add": "Lieferant hinzufügen",
  "vendors.showInactive": "Deaktivierte anzeigen",
  "vendors.empty": "Es sind noch keine Lieferanten angelegt.",
  "vendors.onlyInactive":
    "Es gibt nur deaktivierte Lieferanten. Aktivieren Sie „Deaktivierte anzeigen“, um sie zu sehen.",
  "vendors.noResults": "Keine Lieferanten gefunden.",
  "vendors.search.label": "Lieferanten suchen",
  "vendors.search.placeholder": "Name suchen",
  "vendors.resultCount.one": "1 Lieferant angezeigt.",
  "vendors.resultCount.other": "{count} Lieferanten angezeigt.",
  "vendors.statusBar.close": "Meldung schließen",
  "vendors.column.name": "Name",
  "vendors.column.factor": "Kalkulation",
  "vendors.column.actions": "Aktionen",
  "vendors.status.active": "Aktiv",
  "vendors.status.inactive": "Deaktiviert",
  "vendors.action.edit.label": "{name} bearbeiten",
  "vendors.action.deactivate.label": "{name} deaktivieren",
  "vendors.action.reactivate.label": "{name} reaktivieren",
  "vendors.action.delete.label": "{name} löschen",
  "vendors.form.addTitle": "Lieferant hinzufügen",
  "vendors.form.editTitle": "Lieferant bearbeiten",
  "vendors.form.name": "Name",
  "vendors.form.factor": "Kalkulation",
  "vendors.form.factorHint": "z. B. 2,5",
  "vendors.form.save": "Speichern",
  "vendors.form.saving": "Wird gespeichert …",
  "vendors.form.cancel": "Abbrechen",
  "vendors.form.statusInactive": "Status: Deaktiviert",
  "vendors.error.name.required": "Bitte geben Sie einen Namen ein.",
  "vendors.error.name.tooLong": "Der Name darf höchstens 100 Zeichen lang sein.",
  "vendors.error.name.invalidCharacters":
    "Der Name darf keine Zeilenumbrüche oder Steuerzeichen enthalten.",
  "vendors.error.name.duplicate": "Es gibt bereits einen Lieferanten mit diesem Namen.",
  "vendors.error.factor.required": "Bitte geben Sie die Kalkulation als Zahl ein, z. B. 2,5.",
  "vendors.error.factor.outOfRange": "Die Kalkulation muss zwischen 1,00 und 9,99 liegen.",
  "vendors.error.factor.tooManyDecimals":
    "Die Kalkulation darf höchstens zwei Nachkommastellen haben.",
  "vendors.conflict":
    "Dieser Lieferant wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
  "vendors.details.title": "Lieferant",
  "vendors.details.back": "Zurück zu Lieferanten",
  "vendors.details.status": "Status",
  "vendors.details.stamps": "Angelegt und zuletzt geändert",
  "vendors.details.created": "Angelegt",
  "vendors.details.lastChanged": "Zuletzt geändert",
  "vendors.details.stamp": "{date}, {time} von {name}",
  "vendors.details.gone": "Diesen Lieferanten gibt es nicht mehr.",
  "vendors.gone": "Diesen Lieferanten gibt es nicht mehr. Die Liste wurde aktualisiert.",
  "vendors.saveFailed":
    "Speichern ist fehlgeschlagen. Bitte prüfen Sie die Verbindung und versuchen Sie es erneut.",
  "vendors.created": "Lieferant „{name}“ wurde angelegt.",
  "vendors.saved": "Lieferant „{name}“ wurde gespeichert.",
  "vendors.deactivated": "Lieferant „{name}“ wurde deaktiviert.",
  "vendors.reactivated": "Lieferant „{name}“ wurde reaktiviert.",
  "vendors.deleted": "Lieferant „{name}“ wurde gelöscht.",
  "vendors.deactivate.title": "Lieferant deaktivieren?",
  "vendors.deactivate.body":
    "{name} wird deaktiviert. Bei neuen Artikeln kann dieser Lieferant nicht mehr ausgewählt werden. Vorhandene Artikel und Bestände bleiben unverändert, und der Lieferant kann jederzeit wieder aktiviert werden.",
  "vendors.deactivate.confirm": "Deaktivieren",
  "vendors.reactivate.title": "Lieferant reaktivieren?",
  "vendors.reactivate.body":
    "{name} wird wieder aktiviert und kann bei neuen Artikeln wieder ausgewählt werden.",
  "vendors.reactivate.confirm": "Reaktivieren",
  "vendors.delete.title": "Lieferant löschen?",
  "vendors.delete.body":
    "Möchten Sie den Lieferanten „{name}“ wirklich löschen? Das kann nicht rückgängig gemacht werden.",
  "vendors.delete.confirm": "Endgültig löschen",
  "vendors.history.title": "Verlauf",
  "vendors.history.entry.when": "{date}, {time}",
  "vendors.history.entry.separator": "·",
  "vendors.history.entry.by": "von {name}",
  "vendors.history.field.label": "{field}:",
  "vendors.history.arrow": "→",
  "vendors.history.event.Created": "Angelegt",
  "vendors.history.event.Changed": "Geändert",
  "vendors.history.event.Deactivated": "Deaktiviert",
  "vendors.history.event.Reactivated": "Reaktiviert",
  "vendors.history.event.Deleted": "Gelöscht",
  "vendors.history.field.name": "Name",
  "vendors.history.field.calculationFactor": "Kalkulation",
  "vendors.history.field.isActive": "Status",
  "vendors.history.loadFailed": "Der Verlauf konnte nicht geladen werden.",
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
