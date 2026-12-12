import type { ComponentProps } from "react";
import type { Blocker } from "react-router";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { BulkLabelPrintDialog } from "../labels/BulkLabelPrintDialog";
import { labelBulkSentToText } from "../labels/labelTexts";
import { FinalizeDialog } from "./FinalizeDialog";
import { correctionChange, readCell, type EditorLine } from "./movementDocument";
import { StockRefusalDialog, type StockRefusal } from "./StockRefusalDialog";
import type { EditableMovementType } from "./types";
import type { StockConflictLine } from "../../api/client";

type PrintLines = ComponentProps<typeof BulkLabelPrintDialog>["lines"];

export interface EditorDialogsProps {
  locationName: (locationId: string) => string;
  setMessage: (message: StatusMessage | null) => void;
  /** The bulk print of a delivery ("Alle Etiketten drucken"). */
  bulkPrint: {
    open: boolean;
    restoring: boolean;
    lines: PrintLines;
    onClose: () => void;
  };
  /** The leave guard of unsaved changes. */
  blocker: Blocker;
  /** A location with counts was unticked and waits for the confirmation. */
  removal: { locationId: string; count: number } | null;
  onCancelRemoval: () => void;
  onConfirmRemoval: () => void;
  /** The stock refusal of finalizing; the lines are those of the document, for the names and the recalculated change. */
  refusal: StockRefusal | null;
  lines: readonly EditorLine[];
  onCheckRefusal: () => void;
  onRecalculate: () => Promise<void>;
  finalize: {
    open: boolean;
    type: EditableMovementType;
    summary: ComponentProps<typeof FinalizeDialog>["summary"];
    onCancel: () => void;
    onConfirm: () => Promise<boolean>;
  };
  discard: {
    open: boolean;
    /** What the dialog calls the movement. */
    title: string;
    onCancel: () => void;
    onConfirm: () => Promise<boolean>;
  };
}

/** The change a `stockChanged` line would cause from its new count and the current stock. */
function recalculatedChange(lines: readonly EditorLine[], hit: StockConflictLine): number | null {
  const line = lines.find((l) => l.id === hit.lineId);
  if (!line) return null;
  if (line.enteredAs === "newCount") {
    const count = readCell(line.newCount, true);
    return count.kind === "value" && hit.currentStock !== undefined
      ? Math.round((count.value - Number(hit.currentStock)) * 1000) / 1000
      : null;
  }
  return correctionChange(line);
}

/** The dialogs of the movement editor: bulk print, leaving with unsaved changes, location removal, stock refusal, finalize, discard. */
export function EditorDialogs(props: EditorDialogsProps) {
  const { blocker, removal, lines, locationName, bulkPrint, finalize, discard } = props;
  return (
    <>
      {bulkPrint.open && (
        <BulkLabelPrintDialog
          restoring={bulkPrint.restoring}
          lines={bulkPrint.lines}
          onClose={bulkPrint.onClose}
          onPrinted={({ labelCount, articleCount, printerName }) => {
            bulkPrint.onClose();
            props.setMessage({
              tone: "success",
              text: labelBulkSentToText(labelCount, articleCount, printerName),
            });
          }}
        />
      )}
      <ConfirmDialog
        open={blocker.state === "blocked"}
        title={t("stock.leave.title")}
        body={t("stock.leave.body")}
        confirmLabel={t("stock.leave.confirm")}
        cancelLabel={t("stock.leave.cancel")}
        tone="danger"
        onCancel={() => {
          if (blocker.state === "blocked") blocker.reset();
        }}
        onConfirm={async () => {
          if (blocker.state === "blocked") blocker.proceed();
          return false;
        }}
      />
      <ConfirmDialog
        open={removal !== null}
        title={t("stock.location.remove.title")}
        body={
          removal
            ? t(
                removal.count === 1
                  ? "stock.location.remove.body.one"
                  : "stock.location.remove.body.other",
                { count: removal.count, name: locationName(removal.locationId) },
              )
            : ""
        }
        confirmLabel={t("stock.location.remove.confirm")}
        tone="danger"
        onCancel={props.onCancelRemoval}
        onConfirm={async () => {
          props.onConfirmRemoval();
          return false;
        }}
      />
      <StockRefusalDialog
        refusal={props.refusal}
        articleName={(lineId) => lines.find((l) => l.id === lineId)?.articleName ?? ""}
        locationName={locationName}
        recalculated={(hit) => recalculatedChange(lines, hit)}
        onCheck={props.onCheckRefusal}
        onRecalculate={props.onRecalculate}
      />
      <FinalizeDialog
        open={finalize.open}
        type={finalize.type}
        summary={finalize.summary}
        onCancel={finalize.onCancel}
        onConfirm={finalize.onConfirm}
      />
      <ConfirmDialog
        open={discard.open}
        title={t("stock.discard.title")}
        body={t(lines.length === 1 ? "stock.discard.body.one" : "stock.discard.body.other", {
          title: discard.title,
          lines: lines.length,
        })}
        confirmLabel={t("stock.discard.confirm")}
        tone="danger"
        onCancel={discard.onCancel}
        onConfirm={discard.onConfirm}
      />
    </>
  );
}
