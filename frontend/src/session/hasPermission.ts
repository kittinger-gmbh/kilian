import type { components } from "../api/schema";

export type Permission = components["schemas"]["Permission"];

/**
 * Mirrors the server rule (data-model.md): the API computes the effective permissions per role
 * and returns them with `GET /api/me`, so the UI only checks membership. A user without a role
 * has none.
 */
export function hasPermission(
  user: { permissions: readonly Permission[] },
  permission: Permission,
): boolean {
  return user.permissions.includes(permission);
}
