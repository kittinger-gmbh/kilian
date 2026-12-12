import type { components } from "../../../api/schema";
import type { AdminResourceConfig } from "../useAdminResource";

type Dto = components["schemas"]["DiscountLevelResponse"];

/** A discount level as the list and the details page show it. */
export interface DiscountLevelItem {
  id: string;
  name: string;
  percent: number;
  isDefault: boolean;
  customerCount: number;
}

/** The discount level resource for `useAdminResource`; the list is read and levels are created through it. */
export const discountLevelResource: AdminResourceConfig<DiscountLevelItem, unknown, Dto> = {
  base: "/api/discount-levels",
  toItem: (dto) => ({
    id: dto.id,
    name: dto.name,
    percent: Number(dto.percent),
    isDefault: dto.isDefault,
    customerCount: Number(dto.customerCount),
  }),
};
