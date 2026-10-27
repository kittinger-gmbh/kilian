# UI Contract: Routes, Shell and German Texts

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md)

## Server behaviour by path

The stateless ASP.NET Core container serves everything from one origin.

| Path | No/invalid token | Token, no role | User | Admin |
|---|---|---|---|---|
| static files, `/app-config.json`, `/health/*` | served (anonymous) | served | served | served |
| `GET /api/me` | 401 | 200 (`role: null`) | 200 | 200 |
| other `/api/*` | 401 | 403 | per permission | 200 |
| any other path | `index.html` (SPA fallback) | same | same | same |

The SPA's files contain no data. FR-001 is enforced by the SPA, which renders nothing but "Wird geladen …" until sign-in is complete, and by the API, which returns nothing without a valid token.

## SPA start-up

1. Fetch `/app-config.json`, then initialise MSAL.
2. Run `handleRedirectPromise()`. If Entra returned an error, show the German error page (below).
3. With no account, call `loginRedirect` and carry the requested path in `state`. After sign-in, restore that path if it is local, otherwise go to `/start` (FR-004).
4. With an account, load `GET /api/me` and render the shell.

When MSAL cannot renew a token, or the API returns 401, the SPA shows `session.expired` and calls `loginRedirect`. "Abmelden" calls `logoutRedirect`, which ends the Entra session and returns to `/`. That starts sign-in again.

## SPA routes

| Route | Permission | Renders |
|---|---|---|
| `/` | — | redirect to `/start` |
| `/start` | `sections.start.view` | Start section: greeting "Willkommen, {displayName}!" (FR-022), empty sidebar |
| `/artikelverwaltung` | `sections.articles.view` | Artikelverwaltung section, empty sidebar |
| `/admin` | `sections.admin.view` | Admin section, empty sidebar |
| known route without permission | — | "Kein Zugriff" page (FR-023), HTTP-independent |
| unknown route | — | "Seite nicht gefunden" page with link to Start (FR-023) |
| any route while `role = null` | — | "Konto nicht freigeschaltet" page only (FR-015) |

## Shell layout

- **Desktop (≥ 768 px)**: Header row = logo (40 px tall, top left) · main navigation · user menu (name + "Abmelden"). Below it, a left sidebar (fixed width, `aside aria-label="Aktionen"`) and the main content.
- **Phone (< 768 px)**: Header is one row = icon (32 px) · sidebar button (`aria-expanded`, label "Aktionen anzeigen", only when the section has actions) · name of the current section (e.g. "Start") · burger button (`aria-expanded`, label "Menü öffnen"). The tab strip is not shown. The burger opens a modal `<dialog aria-label="Menü">` panel from the right (Esc or "Menü schließen" closes it, focus returns to the burger, focus is trapped) with, top to bottom, the main navigation (`<nav aria-label="Hauptmenü">`; choosing a link navigates and closes the menu) and, pinned at the bottom, the user menu ("Angemeldet als {name}" + "Abmelden"). The sidebar opens as a modal `<dialog>` panel from the left; Esc or the close button closes it.
- Main navigation: `<nav aria-label="Hauptmenü">` with links; the active link has `aria-current="page"` and a rust underline/marker.
- Document title per route: "{Section} – kilian".

## German texts (complete list for this feature)

| Key | Text |
|---|---|
| nav.start | Start |
| nav.articles | Artikelverwaltung |
| nav.admin | Admin |
| nav.label | Hauptmenü |
| skip.toContent | Zum Inhalt springen |
| sidebar.label | Aktionen |
| sidebar.open | Aktionen anzeigen |
| sidebar.close | Aktionen schließen |
| menu.label | Menü |
| menu.open | Menü öffnen |
| menu.close | Menü schließen |
| user.signedInAs | Angemeldet als {name} |
| auth.signOut | Abmelden |
| auth.signInAgain | Erneut anmelden |
| start.welcome | Willkommen, {name}! |
| error.forbidden.title | Kein Zugriff |
| error.forbidden.body | Sie haben keine Berechtigung für diesen Bereich. |
| error.notFound.title | Seite nicht gefunden |
| error.notFound.body | Die angeforderte Seite existiert nicht. |
| error.backToStart | Zur Startseite |
| error.notEnabled.title | Konto nicht freigeschaltet |
| error.notEnabled.body | Ihr Konto ist für kilian noch nicht freigeschaltet. Bitte wenden Sie sich an eine Administratorin oder einen Administrator. |
| error.network.title | Keine Verbindung |
| error.network.body | Der Server ist gerade nicht erreichbar. Bitte versuchen Sie es in Kürze erneut. |
| error.unexpected.title | Etwas ist schiefgelaufen |
| error.unexpected.body | Ein unerwarteter Fehler ist aufgetreten. Fehler-ID: {traceId} |
| error.retry | Erneut versuchen |
| session.expired | Ihre Sitzung ist abgelaufen. Sie werden zur Anmeldung weitergeleitet … |
| loading | Wird geladen … |

Sign-in failure or cancellation happens on Entra's page, which is shown in German when the browser or account language is German. If Entra redirects back with an error (raised by `handleRedirectPromise`), the SPA shows a German page using `error.unexpected.*` and an `auth.signInAgain` button that calls `loginRedirect` again.
