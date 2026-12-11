import type { components } from "../../api/schema";

/** Shapes of the label print API, aliased from the generated `api/schema.d.ts`. */
export type LabelPrintRequest = components["schemas"]["LabelPrintRequest"];
export type LabelPrintResult = components["schemas"]["LabelPrintResult"];
export type LabelPrintRefusal = components["schemas"]["LabelPrintRefusal"];
/** One item of a print request: an article and how many labels. */
export type LabelPrintItem = components["schemas"]["LabelPrintRequest"]["items"][number];

/** Why a print failed (`LabelPrintResult.reason` of outcome `failed`). */
export type LabelFailureReason =
  "printerOffline" | "notReached" | "printerPaused" | "paperOut" | "printerError";

/** What `useLabelPrint().print` resolves with. */
export type LabelPrintOutcome =
  | { status: "sent"; articleCount: number; labelCount: number }
  | { status: "failed"; reason: string; articleCount: number; labelCount: number }
  | { status: "unknown"; articleCount: number; labelCount: number }
  /** 409 `noEan`: the article has no main EAN (any more). */
  | { status: "noEan"; articleId?: string }
  /** 409 `priceTooHigh`: the selling price is above the highest price a label can carry (9.999,99). */
  | { status: "priceTooHigh"; articleId?: string }
  /** 404 `printerNotFound`: the printer was deleted meanwhile. */
  | { status: "printerNotFound" }
  /** 409 `notLabelPrinter`: the printer is not a label printer. */
  | { status: "notLabelPrinter" }
  /** 409 `printerUnavailable`: the printer cannot take a job now; `printerStatus` is its status. */
  | { status: "printerUnavailable"; printerStatus?: string }
  /** 409 `customerInactive` / `customerAnonymised`: a card label of a customer who is not active (feature 015, US6). */
  | { status: "customerRefused"; code: string }
  /** Network error, 5xx or any other refusal. */
  | { status: "error" };
