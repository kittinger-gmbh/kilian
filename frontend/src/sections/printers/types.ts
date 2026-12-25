import type { components } from "../../api/schema";

// The object types are aliases of the generated API schema (src/api/schema.d.ts, from openapi.json). The printer model, type and status
// are also named enum schemas there; the literal types below stay for the code that compares against them.

/** "LW450" (Dymo LabelWriter 450, label printer) and "TSP143" (Star, receipt printer; feature 012). */
export type PrinterModel = "LW450" | "TSP143";
/** "label" (Etikettendrucker) or "receipt" (Bondrucker, feature 012). */
export type PrinterType = "label" | "receipt";
export type PrinterStatus =
  "notSetUp" | "notConnected" | "switchedOff" | "ready" | "paused" | "noLabels" | "error";

/** A register that chose a receipt printer, as the printer's details name it (feature 012, `usedBy`). */
export type UsedByRegister = components["schemas"]["PrinterUsage"];

/** Schema `Printer` (list item). */
export type Printer = components["schemas"]["PrinterResponse"];

/** Schema `QueueEntry`: one print job waiting in or being printed from the printer's queue. A receipt has `receipt`. */
export type QueueEntry = components["schemas"]["PrinterQueueEntry"];

/** Schema `PrinterCertificate`. Only for `printers.manage`. */
export type PrinterCertificate = components["schemas"]["PrinterCertificateResponse"];

/** Schema `PrinterSetup`. Only for `printers.manage`. */
export type PrinterSetup = components["schemas"]["PrinterSetup"];

/**
 * Schema `PrinterDetails`: a `Printer` with its queue and, for `printers.manage`, setup and certificate. A receipt printer
 * also lists the registers that chose it (`usedBy`, feature 012).
 */
export type PrinterDetails = components["schemas"]["PrinterDetailsResponse"];
