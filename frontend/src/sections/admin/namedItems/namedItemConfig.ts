import type { ConfirmTone } from "../../../components/ConfirmDialog";
import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import type { Refused } from "../../../api/useResourceApi";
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
  /** Movement reasons: the setting "Erlaubt bei Korrekturen" (column, details field, dialog choice, history). */
  correctionDirection: boolean;
}

/** Which stock changes a correction with a movement reason may book. */
export type CorrectionDirection = "both" | "increase" | "decrease";

export const correctionDirections: readonly CorrectionDirection[] = [
  "both",
  "increase",
  "decrease",
];

export const stockLocationConfig: NamedItemConfig = {
  prefix: "stockLocations",
  base: "/api/stock-locations",
  listPath: "/admin/lagerorte",
  fixed: false,
  correctionDirection: false,
};

export const movementReasonConfig: NamedItemConfig = {
  prefix: "movementReasons",
  base: "/api/movement-reasons",
  listPath: "/admin/bewegungsgruende",
  fixed: true,
  correctionDirection: true,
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
      ...(config.correctionDirection
        ? { correctionDirection: text(config, "history.field.correctionDirection") }
        : {}),
    },
    formatValue: (field: string, value: HistoryValue): string => {
      if (value === null) return "";
      if (field === "correctionDirection") return directionText(String(value));
      if (field === "isActive")
        return t(value === true ? "common.status.active" : "common.status.inactive");
      return String(value);
    },
  };
}

/** The muted note under a fixed reason's name. */
export function fixedNote(): string {
  return t("movementReasons.fixed.note");
}

/** The German text of a correction direction ("Nur verringern (−)"). */
export function directionText(direction: string): string {
  return t(
    `movementReasons.correctionDirection.${correctionDirections.includes(direction as CorrectionDirection) ? direction : "both"}` as MessageKey,
  );
}

/** The 409 refusals of deleting or deactivating a named item that the pages show a text for. */
export const namedItemRefusals = [
  "inUse",
  "hasStock",
  "fixedReason",
  "hasInventoryRuns",
  "usedByRegisters",
];

/** Text for a refused change: the refusal code of the config, or nothing when the config has no text for it. */
export function refusalText(config: NamedItemConfig, result: Refused, name: string): string | null {
  const { code, count, names } = result;
  if (code === "usedByRegisters") {
    if (config.prefix !== "stockLocations") return null;
    return text(config, "refusal.usedByRegisters", { names: names.join(", ") });
  }
  if (code === "fixedReason" && config.prefix !== "movementReasons") return null;
  if (code === "hasStock" && config.prefix !== "stockLocations") return null;
  if (code === "hasInventoryRuns") {
    if (config.prefix !== "stockLocations") return null;
    // The German texts have a singular form for exactly one run ("Es gibt 1 Inventur").
    const key = count === 1 ? "refusal.hasInventoryRuns.one" : "refusal.hasInventoryRuns";
    return text(config, key, { name, count });
  }
  return text(config, `refusal.${code}`, { name, count });
}
