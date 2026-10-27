import { t } from "../../i18n/de";
import { useSession } from "../../session/useSession";

export function StartPage() {
  const { user } = useSession();
  return <h1>{t("start.welcome", { name: user.displayName })}</h1>;
}
