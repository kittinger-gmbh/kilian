import type { components } from "../../../api/schema";
import type { AdminResourceConfig } from "../useAdminResource";
import type { TaxRateListItem } from "./TaxRateList";

type TaxRateDto = components["schemas"]["TaxRate"];
export type TaxRateDetails = components["schemas"]["TaxRateDetails"];

/** The tax rate resource for `useAdminResource` / `useAdminResourceApi`; 409 `inUse` is a refusal of a delete or deactivate. */
export const taxRateResource: AdminResourceConfig<
  TaxRateListItem,
  TaxRateDetails,
  TaxRateDto,
  TaxRateDetails
> = {
  base: "/api/tax-rates",
  refusals: ["inUse"],
  toItem: (rate) => ({
    ...rate,
    percentage: Number(rate.percentage),
    proceedsAccountCount: Number(rate.proceedsAccountCount),
  }),
};
