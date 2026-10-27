import type { ReactNode } from "react";
import { Forbidden } from "../pages/Forbidden";
import type { Permission } from "../session/hasPermission";
import { useSession } from "../session/useSession";

/** Renders `children` only when the user holds `permission`; otherwise "Kein Zugriff". */
export function RequirePermission({
  permission,
  children,
}: {
  permission: Permission;
  children: ReactNode;
}) {
  const { hasPermission } = useSession();
  return hasPermission(permission) ? children : <Forbidden />;
}
