import { Badge, type BadgeTone } from "../../../components/Badge";
import { AlertTriangleIcon, CheckCircleIcon } from "../../../components/Icons";
import { t, type MessageKey } from "../../../i18n/de";
import type { components } from "../../../api/schema";

/** The effective status of a card terminal (research R8): text and icon, never colour alone. */
export type CardTerminalStatus = components["schemas"]["CardTerminalStatus"];

const TEXT_KEYS: Record<CardTerminalStatus, MessageKey> = {
  online: "cardTerminals.status.online",
  offline: "cardTerminals.status.offline",
  busy: "cardTerminals.status.busy",
  busyUnclear: "cardTerminals.status.busyUnclear",
  lockInactive: "cardTerminals.status.lockInactive",
  inactive: "cardTerminals.status.inactive",
};

const TONES: Record<CardTerminalStatus, BadgeTone> = {
  online: "success",
  offline: "neutral",
  busy: "neutral",
  busyUnclear: "warning",
  lockInactive: "warning",
  inactive: "neutral",
};

/** The status text of ui-routes.md "Terminal status texts" (shared by the admin list, the register tile and the form). */
export function cardTerminalStatusText(status: CardTerminalStatus): string {
  return t(TEXT_KEYS[status]);
}

/** Statuses that need attention get the warning icon; the text always carries the meaning. */
const WARNING_ICON = new Set<CardTerminalStatus>(["offline", "busyUnclear", "lockInactive"]);

/** Status as a badge with its text and, where it matters, an icon (section 3r, `Badge`). */
export function CardTerminalStatusBadge({ status }: { status: CardTerminalStatus }) {
  return (
    <Badge tone={TONES[status]}>
      {WARNING_ICON.has(status) ? (
        <AlertTriangleIcon size={16} />
      ) : status === "online" ? (
        <CheckCircleIcon size={16} />
      ) : null}
      {cardTerminalStatusText(status)}
    </Badge>
  );
}
