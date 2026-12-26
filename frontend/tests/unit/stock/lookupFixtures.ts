import type { ArticleLookupResult, LookupArticle } from "../../../src/sections/stock/types";

// Fixtures of the article lookup (contracts/openapi.yaml, `LookupArticle`): two active articles of Dekowelt, one deactivated.
export const CANDLE_EAN = "4006381333931";

export const CANDLE: LookupArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000a1",
  name: "Stumpenkerze rot",
  manufacturerNumber: "HK-1043",
  vendor: { id: "00000000-0000-0000-0000-0000000000a1", name: "Dekowelt", isActive: true },
  categoryDisplayName: "Weihnachten | Kerzen",
  isActive: true,
  eans: [CANDLE_EAN],
  mainEan: CANDLE_EAN,
  sellingPrice: 3.5,
  stockTotal: 2.5,
  customerDiscountEligible: true,
  isCommission: false,
  stockAtLocation: 1,
};

export const PAPER: LookupArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000a2",
  name: "Kerzenstummel weiß",
  manufacturerNumber: null,
  vendor: { id: "00000000-0000-0000-0000-0000000000a1", name: "Dekowelt", isActive: true },
  categoryDisplayName: "Weihnachten | Kerzen",
  isActive: false,
  eans: [],
  mainEan: null,
  sellingPrice: null,
  stockTotal: 0,
  customerDiscountEligible: true,
  isCommission: false,
  stockAtLocation: 0,
};

export const OTHER_VENDOR_ARTICLE: LookupArticle = {
  ...CANDLE,
  vendor: { id: "00000000-0000-0000-0000-0000000000a2", name: "Papierhaus", isActive: true },
};

export const noHit: ArticleLookupResult = { kind: "ean" };
export const emptyText: ArticleLookupResult = { kind: "text", matches: [], matchCount: 0 };
