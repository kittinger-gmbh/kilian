import type { components } from "../../../api/schema";
import type { ResourceResult } from "../../../api/useResourceApi";
import type { Stamp } from "../../../components/HistoryList";
import type { AdminResourceConfig } from "../useAdminResource";
import type { SubmitResult } from "./VendorFormDialog";
import type { VendorListItem } from "./VendorList";

type VendorDto = components["schemas"]["Vendor"];
type VendorDetailsDto = components["schemas"]["VendorDetails"];

export interface VendorDetails {
  vendor: VendorListItem;
  etag: string;
  created: Stamp;
  lastChanged: Stamp;
}

const stamp = (s: components["schemas"]["ChangeStamp"]): Stamp => ({
  at: s.at,
  by: s.by ?? undefined,
});

function toItem(vendor: VendorDto): VendorListItem {
  return {
    ...vendor,
    calculationFactor: Number(vendor.calculationFactor),
    activeArticleCount: Number(vendor.activeArticleCount),
  };
}

/** The vendor resource for `useAdminResource` / `useAdminResourceApi`; 409 `hasArticles` and `hasStockMovements` are refusals of a delete. */
export const vendorResource: AdminResourceConfig<
  VendorListItem,
  VendorDetails,
  VendorDto,
  VendorDetailsDto
> = {
  base: "/api/vendors",
  refusals: ["hasArticles", "hasStockMovements"],
  toItem,
  toDetails: (dto) => ({
    vendor: toItem(dto),
    etag: dto.etag,
    created: stamp(dto.created),
    lastChanged: stamp(dto.lastChanged),
  }),
};

/** What the form dialog understands of a save: a refusal (409) cannot happen on an edit and counts as a failure. */
export const toSubmitResult = (result: ResourceResult): SubmitResult =>
  result.kind === "refused" ? { kind: "failed" } : result;
