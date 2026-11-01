import { useCallback, useState } from "react";
import { useLocation } from "react-router";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";

/**
 * Placeholder until the movement list is built. It shows the message a movement page hands over (a discarded draft, a
 * draft that is gone), so those paths already report their outcome.
 */
export function MovementListPage() {
  const location = useLocation();
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  const dismiss = useCallback(() => setMessage(null), []);
  return (
    <>
      <h1>{t("stock.movements.title")}</h1>
      <StatusBar message={message} onDismiss={dismiss} />
    </>
  );
}
