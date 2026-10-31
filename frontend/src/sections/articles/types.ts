// Matches specs/004-article-management/contracts/openapi.yaml until the generated schema has it.

export interface ArticleInput {
  name: string;
  vendorId: string;
  categoryId: string;
  buyingPrice: number;
  sellingPrice: number;
  eans: string[];
  generateCustomEan?: boolean;
}

export interface ChangeStamp {
  at: string;
  by?: string | null;
}

export interface ArticleDetails {
  id: string;
  articleNumber: number;
  name: string;
  vendor: { id: string; name: string; isActive: boolean };
  category: { id: string; displayName: string; isActive: boolean };
  buyingPrice: number;
  sellingPrice: number;
  isActive: boolean;
  etag: string;
  eans: { ean: string; isCustom: boolean }[];
  created: ChangeStamp;
  lastChanged: ChangeStamp;
}
