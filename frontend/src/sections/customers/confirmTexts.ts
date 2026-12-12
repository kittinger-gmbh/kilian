import type { ConfirmTone } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";

/** Which confirmation a customer action shows; decides texts and the confirm button tone. */
export type CustomerConfirmKind = "deactivate" | "reactivate" | "delete" | "anonymise";

const tones: Record<CustomerConfirmKind, ConfirmTone> = {
  deactivate: "accent",
  reactivate: "success",
  delete: "danger",
  anonymise: "danger",
};

/** The customer as the texts name it: display name and customer number. */
export interface ConfirmCustomer {
  name: string;
  /** The schema types the number as number or string. */
  number: number | string;
}

/** Title, body, confirm label and tone of the confirmation dialog for one customer action. */
export function customerConfirmTexts(kind: CustomerConfirmKind, customer: ConfirmCustomer) {
  return {
    title: t(`customers.${kind}.title`),
    body: t(`customers.${kind}.body`, { name: customer.name, number: String(customer.number) }),
    confirmLabel: t(`customers.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the dialog is closed. */
export const closedCustomerTexts = {
  title: "",
  body: "",
  confirmLabel: "",
  tone: "danger" as const,
};

/** The success message of a customer action. */
export function customerDoneText(kind: CustomerConfirmKind, customer: ConfirmCustomer): string {
  if (kind === "anonymise") return t("customers.anonymised", { number: String(customer.number) });
  return t(
    `customers.${kind === "delete" ? "deleted" : kind === "reactivate" ? "reactivated" : "deactivated"}`,
    {
      name: customer.name,
    },
  );
}
