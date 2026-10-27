# Data Model: Application Foundation

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

This feature has **no persistent storage** (see research R5). Everything below exists only as
claims in the Entra access token (validated on every API request), or as constants in code. Names are in
English (FR-025).

## CurrentUser (per request, derived from the validated access token)

| Field | Type | Source claim | Rules |
|---|---|---|---|
| `id` | string (GUID) | `oid` | Stable Entra object id. Used as the user key in logs. Required. |
| `displayName` | string | `name` | Shown in the header and the Start greeting. If empty, falls back to `preferred_username`. |
| `role` | `"Admin"` \| `"User"` \| `null` | `roles` (app roles) | Exactly one role (FR-007). `null` = signed in but not enabled (FR-015). If Entra sends both roles, `Admin` wins and a warning is logged. Unknown role values are ignored. |
| `permissions` | string[] | computed | Effective permissions (see below). Empty when `role` is `null`. |

Kilian stores nothing about the person on the server: no e-mail address and no tokens (GDPR minimisation,
Principle IV). The browser keeps MSAL's token cache in `sessionStorage` (cleared when the tab closes).

**Lifecycle**:

```text
anonymous ──MSAL loginRedirect──▶ signed-in(role=null)  ──▶ sees "Konto nicht freigeschaltet"
                              └──▶ signed-in(role=User|Admin) ──▶ app
signed-in ──logoutRedirect, tab closed, or refresh token expired (24 h)──▶ anonymous
```

A role change in Entra takes effect at the API with the next access token (within ~90 min; research R3).

## Role (constant)

| Value | Meaning |
|---|---|
| `Admin` | Has **every** permission, including ones added in future features (FR-008). |
| `User` | Has only the permissions in the explicit grant list (FR-009). |

Defined as Entra app roles with these exact `value`s. The display names in Entra are "Administrator" and
"Benutzer".

## Permission (constant)

| Permission | Granted to `User` | Guards |
|---|---|---|
| `sections.start.view` | ✅ | Start tab and route |
| `sections.articles.view` | ❌ (FR-014) | Artikelverwaltung tab and route |
| `sections.admin.view` | ❌ (FR-012) | Admin tab and route |

Rule: `has(user, p) = user.role == Admin || (user.role == User && p ∈ UserGrants)`.
Future features add a constant here, and add it to `UserGrants` when Users should have it.

## Section (constant, frontend navigation)

| Key | German label | Path | Required permission | Sidebar actions |
|---|---|---|---|---|
| `start` | Start | `/start` | `sections.start.view` | none |
| `articles` | Artikelverwaltung | `/artikelverwaltung` | `sections.articles.view` | none |
| `admin` | Admin | `/admin` | `sections.admin.view` | none |

Order in the header = order above. `/` redirects to `/start`.

## ClientErrorReport (request payload only, not stored; logged)

| Field | Type | Validation |
|---|---|---|
| `message` | string | required, 1–1000 chars |
| `stack` | string? | ≤ 8000 chars |
| `route` | string | required, local path, ≤ 300 chars |
| `releaseVersion` | string | required, ≤ 64 chars |
| `traceId` | string? | 32 lowercase hex chars if present |
| `occurredAt` | string (ISO-8601) | required |

The server adds the user `id` from the session. The request body is limited to 16 KB, with a rate limit of
20 reports per user per minute (research R13).
