// German UI texts. Keys and wording follow the "German texts" table in
// specs/001-app-foundation/contracts/ui-routes.md. Placeholders such as {name} or {traceId} are
// filled by t().

import { articlesTexts } from "./de/articles";
import { customersTexts } from "./de/customers";
import { inventoryTexts } from "./de/inventory";
import { posTexts } from "./de/pos";
import { masterDataTexts } from "./de/master-data";
import { devicesTexts } from "./de/devices";
import { fiscalTexts } from "./de/fiscal";
import { sharedTexts } from "./de/shared";

export const de = {
  ...articlesTexts,
  ...customersTexts,
  ...inventoryTexts,
  ...posTexts,
  ...masterDataTexts,
  ...devicesTexts,
  ...fiscalTexts,
  ...sharedTexts,
} as const;

export type MessageKey = keyof typeof de;

export type MessageParams = Readonly<Record<string, string | number>>;

/**
 * Returns the German text for `key`, replacing each `{name}` placeholder with the matching value
 * from `params`. A placeholder without a value is left unchanged, so missing data is visible.
 */
export function t(key: MessageKey, params?: MessageParams): string {
  const template: string = de[key];
  if (!params) {
    return template;
  }
  return template.replace(/\{(\w+)\}/g, (match, name: string) =>
    Object.prototype.hasOwnProperty.call(params, name) ? String(params[name]) : match,
  );
}
