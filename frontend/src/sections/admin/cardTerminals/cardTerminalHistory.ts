import type { HistoryEntry, HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t, type MessageKey } from "../../../i18n/de";

/** Event labels of the terminal history (ui-routes.md "Admin: terminal details", item History). */
const EVENT_KEYS: Record<string, MessageKey> = {
  Created: "cardTerminals.history.event.Created",
  Changed: "cardTerminals.history.event.Changed",
  Deactivated: "cardTerminals.history.event.Deactivated",
  Reactivated: "cardTerminals.history.event.Reactivated",
  Deleted: "cardTerminals.history.event.Deleted",
  MenuLockActivated: "cardTerminals.history.event.MenuLockActivated",
  MenuLockFailed: "cardTerminals.history.event.MenuLockFailed",
  PinViewed: "cardTerminals.history.event.PinViewed",
  PinRenewed: "cardTerminals.history.event.PinRenewed",
};

/** Field labels and line texts of the card terminal history (shared `HistoryList`). A PIN is never part of it. */
export const cardTerminalHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("cardTerminals.history.field.name"),
    isActive: t("cardTerminals.history.field.isActive"),
    menuLockError: t("cardTerminals.history.field.menuLockError"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    return String(value);
  },
  formatLine: (entry: HistoryEntry, change) => {
    if (entry.event === "Changed" && change.field === "name") {
      return t("cardTerminals.history.renamed", {
        from: String(change.old ?? ""),
        to: String(change.new ?? ""),
      });
    }
    return undefined;
  },
  eventLabel: (event) => {
    const key = EVENT_KEYS[event];
    return key ? t(key) : event;
  },
};
