import { ConflictError } from "../../api/client";
import { parseDecimal } from "../../components/decimal";
import type { MessageKey } from "../../i18n/de";
import type { EanFieldError } from "./EanListField";
import type { ArticleDetails, ArticleInput } from "./types";

/** Where a delivery returns to after an article was created from it (research R10). */
export const RETURN_PREFIX = "/start/lagerbewegungen/";

/** The delivery to return to, or null: only a path inside the movement pages, never another site or page. */
export function returnPathOf(value: string | null): string | null {
  return value !== null &&
    value.startsWith(RETURN_PREFIX) &&
    !value.includes("..") &&
    !value.includes("//")
    ? value
    : null;
}

export interface VendorOption {
  id: string;
  name: string;
  calculationFactor: number | string;
  isActive: boolean;
}

export interface CategoryOption {
  id: string;
  displayName: string;
  isActive: boolean;
  isLeaf: boolean;
  /** "Kommissionsware" itself (feature 017): no article belongs to it directly. */
  isBuiltIn: boolean;
  /** "Kommissionsware" or one of its subcategories: their articles are commission goods. */
  isCommission: boolean;
}

export type FieldKey =
  | "vendor"
  | "category"
  | "name"
  | "manufacturerNumber"
  | "buyingPrice"
  | "sellingPrice"
  | "valuation";
export type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

/** The values the User edits; prices stay text until they are validated. */
export interface FormValues {
  vendorId: string;
  categoryId: string;
  name: string;
  manufacturerNumber: string;
  buyingText: string;
  /** Only meaningful when `sellingTouched`; otherwise the field shows the suggestion. */
  sellingText: string;
  sellingTouched: boolean;
  /** The optional valuation ("Bewertung", feature 007); empty when none is stored. */
  valuationText: string;
  eans: string[];
  generateCustomEan: boolean;
  /** The checked main EAN; null for an empty list (the field resolves it otherwise). */
  mainEan: string | null;
}

export const EMPTY: FormValues = {
  vendorId: "",
  categoryId: "",
  name: "",
  manufacturerNumber: "",
  buyingText: "",
  sellingText: "",
  sellingTouched: false,
  valuationText: "",
  eans: [],
  generateCustomEan: false,
  mainEan: null,
};

export const MAX_NAME_LENGTH = 200;
export const MAX_MANUFACTURER_NUMBER_LENGTH = 50;
export const FIELD_ORDER: FieldKey[] = [
  "vendor",
  "category",
  "name",
  "manufacturerNumber",
  "buyingPrice",
  "sellingPrice",
  "valuation",
];
/** Server field name -> form field and the codes that have a German text. */
export const SERVER_FIELDS: Record<
  string,
  { field: FieldKey; key: string; codes: readonly string[] }
> = {
  name: { field: "name", key: "name", codes: ["required", "tooLong"] },
  manufacturerNumber: {
    field: "manufacturerNumber",
    key: "manufacturerNumber",
    codes: ["tooLong"],
  },
  vendorId: { field: "vendor", key: "vendor", codes: ["required", "inactive"] },
  categoryId: {
    field: "category",
    key: "category",
    codes: ["required", "inactive", "notLeaf", "builtInCategory", "commissionBoundary"],
  },
  buyingPrice: {
    field: "buyingPrice",
    key: "price",
    codes: ["required", "format", "outOfRange", "tooManyDecimals"],
  },
  sellingPrice: {
    field: "sellingPrice",
    key: "price",
    codes: ["required", "format", "outOfRange", "tooManyDecimals"],
  },
  valuation: {
    field: "valuation",
    key: "valuation",
    codes: ["format", "outOfRange", "tooManyDecimals", "notAllowed"],
  },
};

export const decimalText = (cents: number) => (cents / 100).toFixed(2).replace(".", ",");

/** The price in euros, or the message key for what is wrong with the text. */
export function parsePrice(text: string): { value: number } | { error: MessageKey } {
  if (text.trim() === "") return { error: "articles.error.price.required" };
  const parsed = parseDecimal(text);
  if (!parsed) return { error: "articles.error.price.format" };
  if (parsed.decimals > 2) return { error: "articles.error.price.tooManyDecimals" };
  if (parsed.value < 0.01 || parsed.value > 99999.99) {
    return { error: "articles.error.price.outOfRange" };
  }
  return { value: parsed.value };
}

/** As `parsePrice`, for a price that may be left empty (commission article, feature 017): empty is `null`. */
export function parseOptionalPrice(text: string): { value: number | null } | { error: MessageKey } {
  return text.trim() === "" ? { value: null } : parsePrice(text);
}

/** The valuation in euros, `null` when none is typed, or the message key for what is wrong with the text (feature 007). */
export function parseValuation(text: string): { value: number | null } | { error: MessageKey } {
  if (text.trim() === "") return { value: null };
  const parsed = parseDecimal(text);
  if (!parsed) return { error: "articles.error.valuation.format" };
  if (parsed.decimals > 2) return { error: "articles.error.valuation.tooManyDecimals" };
  if (parsed.value > 99999.99) return { error: "articles.error.valuation.outOfRange" };
  return { value: parsed.value };
}

export function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const errors: FieldErrors = {};
  for (const [name, codes] of Object.entries(serverErrors)) {
    const mapping = SERVER_FIELDS[name];
    const code = mapping && codes.find((c) => mapping.codes.includes(c));
    if (mapping && code) {
      errors[mapping.field] = `articles.error.${mapping.key}.${code}` as MessageKey;
    }
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

/** The server's EAN codes (`eans` and `eans[i]`) and the German texts they show at the field. */
export const EAN_CODES: Record<string, MessageKey> = {
  invalidFormat: "articles.ean.error.format",
  invalidLength: "articles.ean.error.length",
  invalidCheckDigit: "articles.ean.error.checkDigit",
  duplicateInList: "articles.ean.error.duplicate",
  tooMany: "articles.ean.error.tooMany",
  customLimit: "articles.ean.error.customLimit",
};

export function mapEanErrors(serverErrors: Record<string, string[]>): EanFieldError | null {
  for (const [name, codes] of Object.entries(serverErrors)) {
    if (name === "mainEan" && codes.includes("notInList")) {
      return { kind: "text", key: "articles.ean.main.notInList" };
    }
    if (name !== "eans" && !/^eans\[\d+\]$/.test(name)) continue;
    const key = codes.map((code) => EAN_CODES[code]).find(Boolean);
    if (key) return { kind: "text", key };
  }
  return null;
}

/** A 409 for an EAN: already carried by another article, or no custom EAN left. */
export function mapEanConflict(error: ConflictError): EanFieldError | null {
  if (error.code === "eanAssigned" && error.ean && error.article) {
    return { kind: "assigned", ean: error.ean, article: error.article };
  }
  if (error.code === "customRangeExhausted") {
    return { kind: "text", key: "articles.ean.error.exhausted" };
  }
  return null;
}

/** The form values of a stored article (the selling price is kept, never recalculated). */
export function valuesOf(article: ArticleDetails): FormValues {
  // A missing price (commission article, feature 017) is an empty field, never "0,00".
  const centsText = (price: number | string | null) =>
    price === null ? "" : decimalText(Math.round(Number(price) * 100));
  return {
    vendorId: article.vendor.id,
    categoryId: article.category.id,
    name: article.name,
    manufacturerNumber: article.manufacturerNumber ?? "",
    buyingText: centsText(article.buyingPrice),
    sellingText: centsText(article.sellingPrice),
    sellingTouched: true,
    valuationText:
      article.valuation === null || article.valuation === undefined
        ? ""
        : centsText(article.valuation),
    eans: article.eans.map((ean) => ean.ean),
    generateCustomEan: false,
    mainEan: (article.eans.find((ean) => ean.isMain) ?? article.eans[0])?.ean ?? null,
  };
}

/** Client validation of the form values; the input to send when there is nothing to correct. */
export function validateArticleForm(
  values: FormValues,
  prices: {
    hasVendor: boolean;
    buying: ReturnType<typeof parseOptionalPrice>;
    selling: ReturnType<typeof parseOptionalPrice>;
    /** A commission article has no valuation. */
    commission?: boolean;
  },
): { errors: FieldErrors; input?: ArticleInput } {
  const { hasVendor, buying, selling, commission } = prices;
  const found: FieldErrors = {};
  const name = values.name.trim();
  if (!values.vendorId) found.vendor = "articles.error.vendor.required";
  if (!values.categoryId) found.category = "articles.error.category.required";
  if (name === "") found.name = "articles.error.name.required";
  else if (name.length > MAX_NAME_LENGTH) found.name = "articles.error.name.tooLong";
  const manufacturerNumber = values.manufacturerNumber.trim();
  if (manufacturerNumber.length > MAX_MANUFACTURER_NUMBER_LENGTH) {
    found.manufacturerNumber = "articles.error.manufacturerNumber.tooLong";
  }
  if (hasVendor) {
    if ("error" in buying) found.buyingPrice = buying.error;
    if ("error" in selling) found.sellingPrice = selling.error;
  }
  const valuation = commission ? { value: null } : parseValuation(values.valuationText);
  if ("error" in valuation) found.valuation = valuation.error;
  if (
    Object.keys(found).length > 0 ||
    !("value" in buying) ||
    !("value" in selling) ||
    !("value" in valuation)
  ) {
    return { errors: found };
  }
  return {
    errors: found,
    input: {
      name,
      manufacturerNumber: manufacturerNumber === "" ? null : manufacturerNumber,
      vendorId: values.vendorId,
      categoryId: values.categoryId,
      buyingPrice: buying.value,
      sellingPrice: selling.value,
      valuation: valuation.value,
      eans: values.eans,
      generateCustomEan: values.generateCustomEan,
      mainEan:
        values.eans.length === 0
          ? null
          : values.mainEan !== null && values.eans.includes(values.mainEan)
            ? values.mainEan
            : values.eans[0]!,
    },
  };
}
