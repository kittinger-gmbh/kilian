import type { SelectOption } from "../../components/SearchableSelect";
import type { StatusMessage } from "../../components/StatusBar";
import { t, type MessageKey } from "../../i18n/de";
import { cardNumberProblem, groupCardNumber } from "./cardNumber";
import type { CustomerDetails, DiscountLevelResponse } from "./types";

export const NO_LEVEL = "none";

export type FieldKey = "firstName" | "lastName" | "plz" | "email" | "phone" | "cardNumber";
/** The German text of each field's error (already translated). */
export type FieldErrors = Partial<Record<FieldKey, string>>;

/** The values the User edits; the level is an id or `none`. */
export interface FormValues {
  firstName: string;
  lastName: string;
  street: string;
  houseNumber: string;
  plz: string;
  place: string;
  email: string;
  phone: string;
  levelId: string;
  cardNumber: string;
}

/** The page order of the fields; the first one with an error gets the focus. */
export const FIELD_ORDER = [
  "firstName",
  "lastName",
  "street",
  "houseNumber",
  "plz",
  "place",
  "email",
  "phone",
  "cardNumber",
] as const;

const PLZ = /^[1-9]\d{3}$/;
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const PHONE = /^[0-9+\-/() ]+$/;

/** The text of a value for the request: an empty field is `null`. */
export const nullIfEmpty = (value: string): string | null =>
  value.trim() === "" ? null : value.trim();

export function levelOptions(levels: readonly DiscountLevelResponse[]): SelectOption[] {
  return [
    { value: NO_LEVEL, label: t("customers.level.none") },
    ...levels.map((level) => ({
      value: level.id,
      label: t("customers.level.option", {
        name: level.name,
        percent: String(Number(level.percent)).replace(".", ","),
      }),
      isActive: true,
    })),
  ];
}

/** The values of a new customer: the default level is pre-selected. */
export function emptyValues(levels: readonly DiscountLevelResponse[]): FormValues {
  return {
    firstName: "",
    lastName: "",
    street: "",
    houseNumber: "",
    plz: "",
    place: "",
    email: "",
    phone: "",
    levelId: levels.find((level) => level.isDefault)?.id ?? NO_LEVEL,
    cardNumber: "",
  };
}

/** The values of a stored customer (the card number is not edited). */
export function valuesOf(customer: CustomerDetails): FormValues {
  return {
    firstName: customer.firstName ?? "",
    lastName: customer.lastName ?? "",
    street: customer.street ?? "",
    houseNumber: customer.houseNumber ?? "",
    plz: customer.plz ?? "",
    place: customer.place ?? "",
    email: customer.email ?? "",
    phone: customer.phone ?? "",
    levelId: customer.discountLevel?.id ?? NO_LEVEL,
    cardNumber: "",
  };
}

/** The server's field codes and the German texts they show at the field. */
export function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const found: FieldErrors = {};
  const has = (name: string, code: string) => serverErrors[name]?.includes(code) === true;
  if (has("firstName", "required")) found.firstName = t("customers.error.firstName.required");
  if (has("lastName", "required")) found.lastName = t("customers.error.lastName.required");
  if (has("plz", "invalidFormat")) found.plz = t("customers.error.plz.format");
  if (has("email", "invalidFormat")) found.email = t("customers.error.email.format");
  if (has("phone", "invalidFormat")) found.phone = t("customers.error.phone.format");
  const card: Record<string, MessageKey> = {
    invalidCheckDigit: "customers.error.cardNumber.checkDigit",
    invalidFormat: "articles.ean.error.format",
    invalidLength: "articles.ean.error.length",
    outOfRange: "customers.error.cardNumber.range",
  };
  const code = Object.keys(card).find((candidate) => has("cardNumber", candidate));
  if (code) found.cardNumber = t(card[code]!);
  return Object.keys(found).length > 0 ? found : null;
}

/** The client checks of the form; the texts are those of ui-routes.md. */
export function validate(values: FormValues, creating: boolean): FieldErrors {
  const found: FieldErrors = {};
  if (values.firstName.trim() === "") found.firstName = t("customers.error.firstName.required");
  if (values.lastName.trim() === "") found.lastName = t("customers.error.lastName.required");
  const plz = values.plz.trim();
  if (plz !== "" && !PLZ.test(plz)) found.plz = t("customers.error.plz.format");
  const email = values.email.trim();
  if (email !== "" && !EMAIL.test(email)) found.email = t("customers.error.email.format");
  const phone = values.phone.trim();
  if (phone !== "" && !PHONE.test(phone)) found.phone = t("customers.error.phone.format");
  const card = values.cardNumber.trim();
  if (creating && card !== "") {
    const problem = cardNumberProblem(card);
    const texts: Record<string, string> = {
      invalidFormat: t("articles.ean.error.format"),
      invalidLength: t("articles.ean.error.length"),
      invalidCheckDigit: t("customers.error.cardNumber.checkDigit"),
      outOfRange: t("customers.error.cardNumber.range"),
    };
    if (problem) found.cardNumber = texts[problem];
  }
  return found;
}

/**
 * The success text; a generated card number is named after it. The message travels in the router state, which must
 * stay cloneable (a React element there makes `history.pushState` throw): it is a plain string.
 */
export function savedMessage(name: string, generatedNumber: string | null): StatusMessage {
  const saved = t("customers.saved", { name });
  if (generatedNumber === null) return { tone: "success", text: saved };
  const assigned = t("customers.cardNumber.assigned", { number: groupCardNumber(generatedNumber) });
  return { tone: "success", text: `${saved} ${assigned}` };
}
