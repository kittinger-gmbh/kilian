import type { components } from "../../api/schema";

// The object types are aliases of the generated API schema (src/api/schema.d.ts, from openapi.json). The generated document has no
// named enum schemas for the printer model, type and status, so those stay as literal types here.

export type PrinterModel = "LW450";
export type PrinterType = "label";
export type PrinterStatus =
  "notSetUp" | "notConnected" | "switchedOff" | "ready" | "paused" | "noLabels" | "error";

/** Schema `Printer` (list item). */
export type Printer = components["schemas"]["PrinterResponse"];

/** Schema `QueueEntry`: one print job waiting in or being printed from the printer's queue. */
export type QueueEntry = components["schemas"]["PrinterQueueEntry"];

/** Schema `PrinterCertificate`. Only for `printers.manage`. */
export type PrinterCertificate = components["schemas"]["PrinterCertificateResponse"];

/** Schema `PrinterSetup`. Only for `printers.manage`. */
export type PrinterSetup = components["schemas"]["PrinterSetup"];

/** Schema `PrinterDetails`: a `Printer` with its queue and, for `printers.manage`, setup and certificate. */
export type PrinterDetails = components["schemas"]["PrinterDetailsResponse"];
