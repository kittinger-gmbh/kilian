import type { BasketAction, BasketState } from "./basketReducer";

export interface PaymentStepProps {
  registerId: string;
  state: BasketState;
  dispatch: (action: BasketAction) => void;
  /** "Zurück": the basket stays as it is. */
  onBack: () => void;
  /** The success text for the status bar, for example "Verkauf 2 über 9,90 € abgeschlossen.". */
  onSold: (message: string) => void;
}

// STUB (T075, Sonnet): renders nothing until the payment step is implemented.
export function PaymentStep(props: PaymentStepProps) {
  void props;
  return null;
}
