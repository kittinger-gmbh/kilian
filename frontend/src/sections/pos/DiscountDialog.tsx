import type { TransactionDiscount } from "./basketReducer";

/**
 * Stub of the transaction discount dialog (US6, T122 implements it). Renders nothing until then, so the sales page
 * compiles; the dialog's contract is the one of `tests/unit/pos/DiscountDialog.test.tsx`.
 */
export interface DiscountDialogProps {
  open: boolean;
  /** Subtotal after the line discounts, in cents. */
  subtotalCents: number;
  discount: TransactionDiscount | null;
  /** A return line exists: the dialog is disabled with the hint "Bei Rücknahmen ist kein Rabatt auf den Verkauf möglich.". */
  hasReturns: boolean;
  onApply: (discount: TransactionDiscount | null) => void;
  onClose: () => void;
}

export function DiscountDialog(props: DiscountDialogProps) {
  void props;
  return null;
}
