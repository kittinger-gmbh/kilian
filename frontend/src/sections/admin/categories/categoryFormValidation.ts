import type { MessageKey } from "../../../i18n/de";

export type FieldKey = "name" | "account";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;
/** The form state before validation. */
export interface Draft {
  name: string;
  accountId: string;
  noCustomerDiscount: boolean;
}

const MAX_NAME_LENGTH = 100;
// eslint-disable-next-line no-control-regex
const CONTROL_CHARACTERS = /[\u0000-\u001F\u007F]/;
const NAME_CODES = ["required", "tooLong", "invalidCharacters", "duplicate"];

/** `commission`: the account is chosen for a subcategory of "Kommissionsware", where it need not be a proceeds account. */
export function validate(
  name: string,
  accountId: string,
  commission: boolean,
): { errors: FieldErrors; name?: string } {
  const errors: FieldErrors = {};
  const trimmed = name.trim();
  if (trimmed === "") {
    errors.name = "categories.error.name.required";
  } else if (trimmed.length > MAX_NAME_LENGTH) {
    errors.name = "categories.error.name.tooLong";
  } else if (CONTROL_CHARACTERS.test(trimmed)) {
    errors.name = "categories.error.name.invalidCharacters";
  }
  if (accountId === "") {
    errors.account = commission
      ? "categories.error.account.requiredCommission"
      : "categories.error.account.required";
  }
  return errors.name || errors.account ? { errors } : { errors, name: trimmed };
}

/** Maps the server's `{field: [codes]}` to field messages. */
export function mapServerErrors(serverErrors: Record<string, string[]>) {
  const errors: FieldErrors = {};
  let accountRefused = false;
  const parentRefused = (serverErrors.parentId?.length ?? 0) > 0;
  const nameCode = serverErrors.name?.find((c) => NAME_CODES.includes(c));
  if (nameCode) {
    errors.name = `categories.error.name.${nameCode}` as MessageKey;
  }
  const account = serverErrors.proceedsAccountId;
  if (account?.some((c) => c === "notFound" || c === "inactive")) {
    errors.account = "categories.error.account.inactive";
    accountRefused = true;
  } else if (account?.includes("accountKind")) {
    errors.account = "categories.error.account.accountKind";
    accountRefused = true;
  } else if (account?.includes("required")) {
    errors.account = "categories.error.account.required";
  }
  return parentRefused || Object.keys(errors).length > 0
    ? { errors, accountRefused, parentRefused }
    : null;
}
