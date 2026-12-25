import type { components } from "../../../api/schema";
import type { PrinterStatus } from "../../printers/types";

/** The Bondrucker of a register, as the register answers it: name, status (for the status text) and the link target. */
export interface ReceiptPrinterRef {
  id: string;
  name: string;
  status: PrinterStatus;
  statusMessage?: string | null;
}

/** Register shapes of the contract `specs/012-fiscalization-receipts/contracts/openapi.yaml` (generated API types). */
export type RegisterDto = components["schemas"]["Register"];

export type RegisterDetailsDto = components["schemas"]["RegisterDetails"];

/** Body of `POST /api/registers` and `PUT /api/registers/{id}`; `receiptPrinterId` null when no Bondrucker is chosen. */
export type RegisterInput = components["schemas"]["RegisterInput"];
