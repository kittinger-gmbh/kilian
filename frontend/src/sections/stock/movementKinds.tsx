import type { ComponentType } from "react";
import { t, type MessageKey } from "../../i18n/de";
import { CorrectionHeader } from "./CorrectionHeader";
import { DeliveryHeader } from "./DeliveryHeader";
import { formatQuantity } from "../../lib/formatQuantity";
import {
  grandTotal,
  missingHeaderFields,
  type EditorState,
  type HeaderPatch,
  type Problem,
} from "./movementDocument";
import { TransferHeader } from "./TransferHeader";
import type { LocationRef, MovementReason, MovementType, VendorRef } from "./types";

/** What every header component gets; a type's header reports its choices as patches of the editor state. */
export interface HeaderProps {
  state: EditorState;
  vendors: readonly VendorRef[];
  locations: readonly LocationRef[];
  /** Correction: the movement reasons (the header offers the active Admin-created ones). */
  reasons: readonly MovementReason[];
  /** Correction: whether the person may manage reasons (the header links to them when none exists). */
  canManageReasons: boolean;
  /** Correction: the draft reverts another movement, so its reason is the fixed "Storno" (no choice). */
  revert?: boolean;
  /** True while the lists load. */
  disabled: boolean;
  /** The draft has lines: the vendor (delivery), source and destination (transfer), reason and location (correction) cannot change. */
  locked: boolean;
  /** The `incomplete` problems to show (empty until the first attempt to finalize). */
  problems: readonly Problem[];
  onChange: (patch: HeaderPatch) => void;
  /** Delivery: a location checkbox. The editor asks before it removes a location that has counts. */
  onToggleLocation: (locationId: string, checked: boolean) => void;
}

/**
 * Everything the editor page needs to know about one movement type. The page, the autosave and the line list stay as they are;
 * a type adds its header, its texts and its rules here.
 */
export interface MovementKind {
  /** The `h1` of a movement that was not saved yet. */
  titleKey: MessageKey;
  Header: ComponentType<HeaderProps>;
  /** Shown beside the disabled lookup field while the header is incomplete. */
  incompleteHint: MessageKey;
  /** Whether the lookup may run: the header fields the lookup needs are chosen. */
  isReady: (state: EditorState) => boolean;
  /** Query parameters of the article lookup (`vendorId` for deliveries, `locationId` for transfer and correction). */
  lookupParams: (state: EditorState) => Record<string, string>;
  /** Which stock the lookup preview shows: the total, or the stock at the location. */
  stockOf: "total" | "location";
  /** Deliveries offer to create an article for a miss. */
  canCreateArticle: boolean;
  /** The summary line of the finalize dialog. */
  finalizeSummary: (state: EditorState, names: FinalizeNames) => string;
}

/** The names a finalize summary shows. */
export interface FinalizeNames {
  locationName: (id: string) => string;
  reasonName: string;
}

export const movementKinds: Partial<Record<MovementType, MovementKind>> = {
  delivery: {
    titleKey: "stock.delivery.title",
    Header: DeliveryHeader,
    incompleteHint: "stock.delivery.incompleteHint",
    isReady: (state) => missingHeaderFields(state).length === 0,
    lookupParams: (state) => ({ vendorId: state.vendorId }),
    stockOf: "total",
    canCreateArticle: true,
    finalizeSummary: (state, names) =>
      t("stock.finalize.summary.delivery", {
        lines: state.lines.length,
        total: formatQuantity(grandTotal(state)),
        locations: state.locationIds.map(names.locationName).join(", "),
      }),
  },
  transfer: {
    titleKey: "stock.transfer.title",
    Header: TransferHeader,
    incompleteHint: "stock.transfer.incompleteHint",
    isReady: (state) => missingHeaderFields(state).length === 0,
    lookupParams: (state) => ({ locationId: state.sourceLocationId }),
    stockOf: "location",
    canCreateArticle: false,
    finalizeSummary: (state, names) =>
      t("stock.finalize.summary.transfer", {
        lines: state.lines.length,
        total: formatQuantity(grandTotal(state)),
        from: names.locationName(state.sourceLocationId),
        to: names.locationName(state.destinationLocationId),
      }),
  },
  correction: {
    titleKey: "stock.correction.title",
    Header: CorrectionHeader,
    incompleteHint: "stock.correction.incompleteHint",
    isReady: (state) => state.reasonId !== "" && state.correctionLocationId !== "",
    lookupParams: (state) => ({ locationId: state.correctionLocationId }),
    stockOf: "location",
    canCreateArticle: false,
    finalizeSummary: (state, names) =>
      state.lines.length === 1
        ? t("stock.finalize.summary.correction.one", { reason: names.reasonName })
        : t("stock.finalize.summary.correction", {
            lines: state.lines.length,
            reason: names.reasonName,
          }),
  },
};
