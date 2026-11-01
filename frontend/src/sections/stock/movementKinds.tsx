import type { ComponentType } from "react";
import { t, type MessageKey } from "../../i18n/de";
import { DeliveryHeader } from "./DeliveryHeader";
import { formatQuantity } from "./formatQuantity";
import { grandTotal, type EditorState, type HeaderPatch, type Problem } from "./movementDocument";
import type { LocationRef, MovementType, VendorRef } from "./types";

/** What every header component gets; a type's header reports its choices as patches of the editor state. */
export interface HeaderProps {
  state: EditorState;
  vendors: readonly VendorRef[];
  locations: readonly LocationRef[];
  /** True while the lists load. */
  disabled: boolean;
  /** The `incomplete` problems to show (empty until the first attempt to finalize). */
  problems: readonly Problem[];
  onChange: (patch: HeaderPatch) => void;
  /** Delivery: a location checkbox. The editor asks before it removes a location that has counts. */
  onToggleLocation: (locationId: string, checked: boolean) => void;
}

/**
 * Everything the editor page needs to know about one movement type. Transfer (US5) and correction (US6) add an entry here
 * with their header component and their texts; the page, the autosave and the line list stay as they are.
 */
export interface MovementKind {
  /** The `h1` of a movement that was not saved yet. */
  titleKey: MessageKey;
  Header: ComponentType<HeaderProps>;
  /** Shown beside the disabled lookup field while the header is incomplete. */
  incompleteHint: MessageKey;
  /** Query parameters of the article lookup (`vendorId` for deliveries, `locationId` for transfer and correction). */
  lookupParams: (state: EditorState) => Record<string, string>;
  /** Which stock the lookup preview shows: the total, or the stock at the location. */
  stockOf: "total" | "location";
  /** Deliveries offer to create an article for a miss. */
  canCreateArticle: boolean;
  /** The summary line of the finalize dialog. */
  finalizeSummary: (state: EditorState, locationName: (id: string) => string) => string;
}

export const movementKinds: Partial<Record<MovementType, MovementKind>> = {
  delivery: {
    titleKey: "stock.delivery.title",
    Header: DeliveryHeader,
    incompleteHint: "stock.delivery.incompleteHint",
    lookupParams: (state) => ({ vendorId: state.vendorId }),
    stockOf: "total",
    canCreateArticle: true,
    finalizeSummary: (state, locationName) =>
      t("stock.finalize.summary.delivery", {
        lines: state.lines.length,
        total: formatQuantity(grandTotal(state)),
        locations: state.locationIds.map(locationName).join(", "),
      }),
  },
};
