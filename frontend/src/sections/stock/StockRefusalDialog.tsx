import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import { formatQuantity, formatSignedQuantity } from "../../lib/formatQuantity";
import type { StockConflictLine } from "../../api/client";

/** A refused finalize that the stock caused: `insufficientStock` (lines with what is there) or `stockChanged` (lines to recalculate). */
export interface StockRefusal {
  code: "insufficientStock" | "stockChanged";
  lines: StockConflictLine[];
}

export interface StockRefusalDialogProps {
  refusal: StockRefusal | null;
  articleName: (lineId: string) => string;
  locationName: (locationId: string) => string;
  /** `stockChanged`: the change the line would cause from its new count and the current stock. */
  recalculated: (line: StockConflictLine) => number | null;
  /** Closes the dialog; the lines stay as they are. */
  onCheck: () => void;
  /** `stockChanged`: saves the recalculated lines and finalizes again. */
  onRecalculate: () => Promise<void>;
}

/** "Bestand hat sich geändert": one line per article and location with the figures; a changed stock can be taken over. */
export function StockRefusalDialog({
  refusal,
  articleName,
  locationName,
  recalculated,
  onCheck,
  onRecalculate,
}: StockRefusalDialogProps) {
  const changed = refusal?.code === "stockChanged";
  const body = refusal ? (
    <ul>
      {refusal.lines.map((line) => {
        const article = articleName(line.lineId);
        const location = locationName(line.locationId ?? "");
        if (refusal.code === "insufficientStock") {
          return (
            <li key={line.lineId}>
              {t("stock.refusal.insufficient", {
                article,
                location,
                available: formatQuantity(Number(line.available ?? 0)),
              })}
            </li>
          );
        }
        const change = recalculated(line);
        return (
          <li key={line.lineId}>
            {t("stock.refusal.changed", {
              article,
              location,
              base: formatQuantity(Number(line.baseStock ?? 0)),
              current: formatQuantity(Number(line.currentStock ?? 0)),
              change: formatSignedQuantity(change ?? 0),
            })}
          </li>
        );
      })}
    </ul>
  ) : null;

  return (
    <ConfirmDialog
      open={refusal !== null}
      title={t("stock.refusal.title")}
      body={body}
      confirmLabel={changed ? t("stock.refusal.recalculate") : t("stock.refusal.check")}
      cancelLabel={changed ? t("stock.refusal.check") : undefined}
      tone={changed ? "accent" : "neutral"}
      onCancel={onCheck}
      onConfirm={async () => {
        if (changed) {
          await onRecalculate();
        } else {
          onCheck();
        }
        return false;
      }}
    />
  );
}
