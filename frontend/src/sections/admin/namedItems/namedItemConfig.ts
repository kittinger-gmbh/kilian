import type { ConfirmTone } from "../../../components/ConfirmDialog";
import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t, type MessageKey, type MessageParams } from "../../../i18n/de";

/**
 * What differs between the two name-only admin lists of feature 005: stock locations and movement reasons.
 * The texts are the German keys `{prefix}.*` of i18n/de.ts; the API is the collection at `base`.
 */
export interface NamedItemConfig {
  prefix: "stockLocations" | "movementReasons";
  base: "/api/stock-locations" | "/api/movement-reasons";
  listPath: "/admin/lagerorte" | "/admin/bewegungsgruende";
  /** Movement reasons: the four seeded reasons (`fixedKind` set) show the badge "Fest" and have no actions. */
  fixed: boolean;
}

export const stockLocationConfig: NamedItemConfig = {
  prefix: "stockLocations",
  base: "/api/stock-locations",
  listPath: "/admin/lagerorte",
  fixed: false,
};

export const movementReasonConfig: NamedItemConfig = {
  prefix: "movementReasons",
  base: "/api/movement-reasons",
  listPath: "/admin/bewegungsgruende",
  fixed: true,
};

export type NamedItemConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<NamedItemConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/** The German text `{prefix}.{key}` with its placeholders filled in. */
export function text(config: NamedItemConfig, key: string, params?: MessageParams): string {
  return t(`${config.prefix}.${key}` as MessageKey, params);
}

/** Title, body, confirm label and tone of the confirmation for one action. */
export function confirmTexts(config: NamedItemConfig, kind: NamedItemConfirmKind, name: string) {
  return {
    title: text(config, `${kind}.title`),
    body: text(config, `${kind}.body`, { name }),
    confirmLabel: text(config, `${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the confirmation is closed. */
export const closedTexts = { title: "", body: "", confirmLabel: "", tone: "danger" as const };

/** Field labels and status values of the history of one item. */
export function historyFormat(config: NamedItemConfig): HistoryFormat {
  return {
    fieldLabels: {
      name: text(config, "history.field.name"),
      isActive: text(config, "history.field.isActive"),
    },
    formatValue: (field: string, value: HistoryValue): string => {
      if (value === null) return "";
      if (field === "isActive")
        return t(value === true ? "common.status.active" : "common.status.inactive");
      return String(value);
    },
  };
}

/** The muted note under a fixed reason's name. */
export function fixedNote(fixedKind: string | null | undefined): string {
  return t(
    fixedKind === "sale" ? "movementReasons.fixed.note.sale" : "movementReasons.fixed.note.default",
  );
}

/** Text for a refused change: the refusal code of the config, or nothing when the config has no text for it. */
export function refusalText(
  config: NamedItemConfig,
  code: "inUse" | "hasStock" | "fixedReason",
  name: string,
  count?: number,
): string | null {
  if (code === "fixedReason" && config.prefix !== "movementReasons") return null;
  if (code === "hasStock" && config.prefix !== "stockLocations") return null;
  return text(config, `refusal.${code}`, { name, count: count ?? 0 });
}
