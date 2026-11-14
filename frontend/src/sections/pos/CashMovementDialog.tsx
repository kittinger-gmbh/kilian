/**
 * Stub of the deposit and withdrawal dialog (US5, T111 implements it). Renders nothing until then, so the sales page
 * compiles; the dialog's contract is the one of `tests/unit/pos/CashMovementDialog.test.tsx`.
 */
export interface CashMovementDialogProps {
  open: boolean;
  registerId: string;
  kind: "deposit" | "withdrawal";
  onClose: () => void;
  /** The success text for the status bar, for example "Einlage 1 über 100,00 € gespeichert.". */
  onSaved: (message: string) => void;
}

export function CashMovementDialog(props: CashMovementDialogProps) {
  void props;
  return null;
}
