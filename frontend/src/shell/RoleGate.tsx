import { AccountNotEnabled } from "../pages/AccountNotEnabled";
import { useSession } from "../session/useSession";
import { AppShell } from "./AppShell";

/** Shows only "Konto nicht freigeschaltet" (no shell, no routes) for accounts without a role. */
export function RoleGate() {
  const { user } = useSession();
  return user.role === null ? <AccountNotEnabled /> : <AppShell />;
}
