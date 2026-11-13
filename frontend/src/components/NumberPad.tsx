/**
 * Touch number pad (research R11). Stub: the implementation follows with the Sonnet task T022.
 */
export interface NumberPadProps {
  open: boolean;
  title: string;
  value: string;
  onChange: (value: string) => void;
  onClose: () => void;
  allowNegative?: boolean;
  maxDecimals?: number;
  integerOnly?: boolean;
}

export function NumberPad(props: NumberPadProps) {
  void props;
  return null;
}
