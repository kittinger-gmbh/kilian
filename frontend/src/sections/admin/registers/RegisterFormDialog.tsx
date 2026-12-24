import { useId, useRef, useState } from "react";
import { Link } from "react-router";
import styles from "../../../components/FormDialog.module.css";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { useRegisterOptions } from "./useRegisterOptions";
import { t, type MessageKey } from "../../../i18n/de";
import type { AccountKind } from "../proceedsAccounts/accountNumber";
import type { RegisterWriteResult } from "./registerResource";
import { ViewState } from "../../../components/ViewState";
import { useDialogShell, useEditLoader } from "../../../components/useDialogShell";
import { useFormState } from "../../../components/useFormState";
import type { CardTerminalStatus } from "../cardTerminals/cardTerminalStatus";
import { printerStatusText } from "../../printers/printerTexts";
import type { ReceiptPrinterRef } from "./types";

/** The values the form submits (names trimmed by the form). `cardTerminalId` is null for "Kein Kartenterminal"; `receiptPrinterId` is null when no Bondrucker is chosen. */
export interface RegisterFormValues {
  name: string;
  locationId: string;
  accountId: string;
  cardTerminalId: string | null;
  receiptPrinterId: string | null;
}

/** A card terminal a register can take (feature 013): active terminals, with the status of the terminal. */
export interface CardTerminalOption {
  id: string;
  name: string;
  status: CardTerminalStatus;
}

export interface LocationOption {
  id: string;
  name: string;
  isActive: boolean;
}

export interface AccountOption {
  id: string;
  accountNumber: number;
  name: string;
  isActive: boolean;
}

/** The register as the edit dialog needs it (read from the server when the dialog opens). */
export interface EditableRegister {
  name: string;
  location: { id: string; name: string; isActive?: boolean };
  account: {
    id: string;
    accountNumber: number;
    name: string;
    kind: AccountKind;
    isActive: boolean;
  };
  /** Once a register has transactions its account cannot change any more. */
  hasTransactions: boolean;
  /** The card terminal the register takes card payments on, if any. */
  cardTerminal?: CardTerminalOption | null;
  /** The chosen Bondrucker, or none (feature 012). */
  receiptPrinter?: ReceiptPrinterRef | null;
  etag: string;
}

export interface RegisterFormDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Edit mode: the register to edit. */
  registerId?: string;
  /** Called on cancel/Esc, after a successful save and when the register is gone. */
  onClose: () => void;
  /** `etag` is passed in edit mode (sent as If-Match). */
  onSubmit: (
    values: RegisterFormValues,
    id?: string,
    etag?: string,
  ) => Promise<RegisterWriteResult>;
  /** The locations to choose from (inactive ones only when the register already has them). */
  loadLocations: () => Promise<LocationOption[]>;
  /** The asset accounts (2000 to 2999) to choose from. */
  loadAccounts: () => Promise<AccountOption[]>;
  /** The active card terminals to choose from (a failed load leaves only "Kein Kartenterminal"). */
  loadCardTerminals: () => Promise<CardTerminalOption[]>;
  /** The receipt printers (Bondrucker, feature 012) to choose from, each with its status. */
  loadReceiptPrinters: () => Promise<ReceiptPrinterRef[]>;
  /** Edit mode: reads the register; rejects with NotFoundError when it is gone. */
  loadRegister?: (id: string) => Promise<EditableRegister>;
  /** Edit mode: the register does not exist any more (called before `onClose`). */
  onGone?: () => void;
}

type FieldKey = "name" | "location" | "account" | "cardTerminal" | "receiptPrinter";

/** The form state before validation; `cardTerminalId` is "" for "Kein Kartenterminal". */
interface Draft {
  name: string;
  locationId: string;
  accountId: string;
  cardTerminalId: string;
  /** "" for no Bondrucker. */
  receiptPrinterId: string;
}
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

const MAX_NAME_LENGTH = 100;

function validate(values: Draft): {
  errors: FieldErrors;
  input?: RegisterFormValues;
} {
  const errors: FieldErrors = {};
  const name = values.name.trim();
  if (name === "") {
    errors.name = "registers.error.name.required";
  } else if (name.length > MAX_NAME_LENGTH) {
    errors.name = "registers.error.name.tooLong";
  }
  if (values.locationId === "") {
    errors.location = "registers.error.location.required";
  }
  if (values.accountId === "") {
    errors.account = "registers.error.account.required";
  }
  return errors.name || errors.location || errors.account
    ? { errors }
    : {
        errors,
        input: {
          name,
          locationId: values.locationId,
          accountId: values.accountId,
          cardTerminalId: values.cardTerminalId === "" ? null : values.cardTerminalId,
          receiptPrinterId: values.receiptPrinterId === "" ? null : values.receiptPrinterId,
        },
      };
}

/** Maps the server's `{field: [codes]}` to field messages. */
function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const errors: FieldErrors = {};
  if (serverErrors.name?.includes("nameTaken")) {
    errors.name = "registers.refusal.nameTaken";
  } else if (serverErrors.name?.includes("tooLong")) {
    errors.name = "registers.error.name.tooLong";
  } else if (serverErrors.name?.includes("required")) {
    errors.name = "registers.error.name.required";
  }
  if (serverErrors.locationId?.some((c) => c === "notFound" || c === "inactive")) {
    errors.location = "registers.error.location.inactive";
  } else if (serverErrors.locationId?.includes("required")) {
    errors.location = "registers.error.location.required";
  }
  if (serverErrors.accountId?.some((c) => ["notFound", "inactive", "accountKind"].includes(c))) {
    errors.account = "registers.error.account.inactive";
  } else if (serverErrors.accountId?.includes("required")) {
    errors.account = "registers.error.account.required";
  }
  if (serverErrors.cardTerminalId?.some((c) => c === "notFound" || c === "inactive")) {
    errors.cardTerminal = "registers.error.cardTerminal.inactive";
  }
  if (serverErrors.receiptPrinterId?.includes("notReceiptPrinter")) {
    errors.receiptPrinter = "registers.refusal.notReceiptPrinter";
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

/** Native `<dialog>` for adding a register and editing its name, location and account. */
export function RegisterFormDialog({
  open,
  mode,
  registerId,
  onClose,
  onSubmit,
  loadLocations,
  loadAccounts,
  loadCardTerminals,
  loadReceiptPrinters,
  loadRegister,
  onGone,
}: RegisterFormDialogProps) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);

  return (
    <dialog {...dialogProps} className={styles.dialog}>
      {open &&
        (mode === "edit" && registerId !== undefined && loadRegister ? (
          <EditRegister
            registerId={registerId}
            titleId={titleId}
            onClose={onClose}
            onSubmit={onSubmit}
            loadLocations={loadLocations}
            loadAccounts={loadAccounts}
            loadCardTerminals={loadCardTerminals}
            loadReceiptPrinters={loadReceiptPrinters}
            loadRegister={loadRegister}
            onGone={onGone}
          />
        ) : (
          <RegisterForm
            mode="add"
            titleId={titleId}
            onCancel={onClose}
            onSubmit={(values) => onSubmit(values)}
            onSaved={onClose}
            loadLocations={loadLocations}
            loadAccounts={loadAccounts}
            loadCardTerminals={loadCardTerminals}
            loadReceiptPrinters={loadReceiptPrinters}
          />
        ))}
    </dialog>
  );
}

interface EditRegisterProps {
  registerId: string;
  titleId: string;
  onClose: () => void;
  onSubmit: RegisterFormDialogProps["onSubmit"];
  loadLocations: () => Promise<LocationOption[]>;
  loadAccounts: () => Promise<AccountOption[]>;
  loadCardTerminals: () => Promise<CardTerminalOption[]>;
  loadReceiptPrinters: () => Promise<ReceiptPrinterRef[]>;
  loadRegister: (id: string) => Promise<EditableRegister>;
  onGone?: () => void;
}

/** Edit mode: loads the register, then renders the form; a 412 re-reads it and shows the conflict. */
function EditRegister({
  registerId,
  titleId,
  onClose,
  onSubmit,
  loadLocations,
  loadAccounts,
  loadCardTerminals,
  loadReceiptPrinters,
  loadRegister,
  onGone,
}: EditRegisterProps) {
  const { loaded, loadFailed, afterSubmit } = useEditLoader({
    id: registerId,
    load: loadRegister,
    onGone,
    onClose,
  });

  if (!loaded) {
    return (
      <div>
        <h2 id={titleId} className={styles.title}>
          {t("registers.form.editTitle")}
        </h2>
        {loadFailed ? (
          <ViewState kind="error" alert text={t("error.network.body")} />
        ) : (
          <ViewState kind="loading" />
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={onClose}>
            {t("common.cancel")}
          </button>
        </div>
      </div>
    );
  }

  const { data: register, version, conflict } = loaded;

  const submit = async (values: RegisterFormValues): Promise<RegisterWriteResult> =>
    afterSubmit(await onSubmit(values, registerId, register.etag), loaded);

  return (
    <RegisterForm
      key={version}
      mode="edit"
      titleId={titleId}
      onCancel={onClose}
      onSubmit={submit}
      onSaved={onClose}
      loadLocations={loadLocations}
      loadAccounts={loadAccounts}
      loadCardTerminals={loadCardTerminals}
      loadReceiptPrinters={loadReceiptPrinters}
      initial={register}
      initialConflict={conflict}
    />
  );
}

interface RegisterFormProps {
  mode: "add" | "edit";
  titleId: string;
  onCancel: () => void;
  onSubmit: (values: RegisterFormValues) => Promise<RegisterWriteResult>;
  onSaved: () => void;
  loadLocations: () => Promise<LocationOption[]>;
  loadAccounts: () => Promise<AccountOption[]>;
  loadCardTerminals: () => Promise<CardTerminalOption[]>;
  loadReceiptPrinters: () => Promise<ReceiptPrinterRef[]>;
  /** Edit mode: the register the values start from. */
  initial?: EditableRegister;
  /** Edit mode: shows `registers.form.conflict` above the fields until the next save. */
  initialConflict?: boolean;
}

/** Mounted only while the dialog is open, so every opening starts empty (add) or loaded (edit). */
function RegisterForm({
  mode,
  titleId,
  onCancel,
  onSubmit,
  onSaved,
  loadLocations,
  loadAccounts,
  loadCardTerminals,
  loadReceiptPrinters,
  initial,
  initialConflict = false,
}: RegisterFormProps) {
  const [accountLockedRefusal, setAccountLockedRefusal] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const nameErrorId = useId();
  const locationErrorId = useId();
  const accountErrorId = useId();
  const accountHintId = useId();
  const cardTerminalErrorId = useId();
  const receiptErrorId = useId();
  const receiptHintId = useId();
  const { values, setValue, errors, failed, conflict, saving, handleSubmit } = useFormState<
    Draft,
    RegisterFormValues,
    FieldKey,
    MessageKey
  >({
    initial: {
      name: initial?.name ?? "",
      locationId: initial?.location.id ?? "",
      accountId: initial?.account.id ?? "",
      cardTerminalId: initial?.cardTerminal?.id ?? "",
      receiptPrinterId: initial?.receiptPrinter?.id ?? "",
    },
    initialConflict,
    validate,
    mapServerErrors,
    submit: async (input) => {
      const result = await onSubmit(input);
      if (result.kind === "refused") {
        // Only a locked account has its own text; every other refusal is a plain failure.
        setAccountLockedRefusal(result.code === "accountLocked");
        return { kind: "failed" };
      }
      return result;
    },
    onSaved,
    onSubmitStart: () => setAccountLockedRefusal(false),
    focusFirstInvalid: (found) => {
      const target = found.name
        ? nameRef.current
        : (document.getElementById(`${titleId}-location`) ??
          document.getElementById(`${titleId}-account`));
      target?.focus();
    },
  });
  const { name, locationId, accountId, cardTerminalId, receiptPrinterId } = values;

  const { locations, accounts, locationOptions, accountOptions, terminalOptions, receiptPrinters } =
    useRegisterOptions({
      initial,
      loadLocations,
      loadAccounts,
      loadCardTerminals,
      loadReceiptPrinters,
    });
  const accountLocked = mode === "edit" && initial?.hasTransactions === true;

  return (
    <form noValidate onSubmit={(event) => void handleSubmit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t(mode === "add" ? "registers.form.addTitle" : "registers.form.editTitle")}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {t("registers.form.conflict")}
        </p>
      )}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("registers.form.name")}</label>
        <input
          ref={nameRef}
          id={`${titleId}-name`}
          type="text"
          autoComplete="off"
          value={name}
          aria-invalid={errors.name ? true : undefined}
          aria-describedby={errors.name ? nameErrorId : undefined}
          onChange={(event) => setValue("name", event.target.value)}
        />
        {errors.name && (
          <p id={nameErrorId} className={styles.error}>
            {t(errors.name)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label id={`${titleId}-location-label`} htmlFor={`${titleId}-location`}>
          {t("registers.form.location")}
        </label>
        <SearchableSelect
          id={`${titleId}-location`}
          label={t("registers.form.location")}
          labelledBy={`${titleId}-location-label`}
          placeholder={t("registers.form.choose")}
          value={locationId}
          invalid={!!errors.location}
          describedBy={errors.location ? locationErrorId : undefined}
          options={locationOptions}
          onChange={(id) => setValue("locationId", id)}
        />
        {locations.length === 0 && <p className={styles.hint}>{t("registers.form.noLocations")}</p>}
        {errors.location && (
          <p id={locationErrorId} className={styles.error}>
            {t(errors.location)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label id={`${titleId}-account-label`} htmlFor={`${titleId}-account`}>
          {t("registers.form.account")}
        </label>
        <SearchableSelect
          id={`${titleId}-account`}
          label={t("registers.form.account")}
          labelledBy={`${titleId}-account-label`}
          placeholder={t("registers.form.choose")}
          value={accountId}
          invalid={!!errors.account}
          disabled={accountLocked}
          describedBy={
            [errors.account ? accountErrorId : "", accountLocked ? accountHintId : ""]
              .filter(Boolean)
              .join(" ") || undefined
          }
          options={accountOptions}
          onChange={(id) => setValue("accountId", id)}
        />
        {accountLocked && (
          <p id={accountHintId} className={styles.hint}>
            {t("registers.form.accountLocked")}
          </p>
        )}
        {!accountLocked && accounts.length === 0 && (
          <p className={styles.hint}>{t("registers.form.noAccounts")}</p>
        )}
        {errors.account && (
          <p id={accountErrorId} className={styles.error}>
            {t(errors.account)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        {receiptPrinters.length === 0 ? (
          <p id={receiptHintId} className={styles.hint}>
            {t("registers.form.noReceiptPrinters")}{" "}
            <Link to="/admin/drucker">{t("registers.form.noReceiptPrintersLink")}</Link>
          </p>
        ) : (
          <>
            <label id={`${titleId}-receipt-label`} htmlFor={`${titleId}-receipt`}>
              {t("registers.form.receiptPrinter")}
            </label>
            <SearchableSelect
              id={`${titleId}-receipt`}
              label={t("registers.form.receiptPrinter")}
              labelledBy={`${titleId}-receipt-label`}
              placeholder={t("registers.form.choose")}
              allLabel={mode === "edit" ? t("registers.form.noReceiptPrinterOption") : undefined}
              value={receiptPrinterId}
              invalid={!!errors.receiptPrinter}
              describedBy={
                [errors.receiptPrinter ? receiptErrorId : "", receiptHintId]
                  .filter(Boolean)
                  .join(" ") || undefined
              }
              options={receiptPrinters.map((printer) => ({
                value: printer.id,
                label: printer.name,
                detail: printerStatusText({
                  status: printer.status,
                  statusMessage: printer.statusMessage,
                  type: "receipt",
                }),
              }))}
              onChange={(id) => setValue("receiptPrinterId", id)}
            />
            <p id={receiptHintId} className={styles.hint}>
              {t("registers.form.receiptPrinterHint")}
            </p>
          </>
        )}
        {errors.receiptPrinter && (
          <p id={receiptErrorId} className={styles.error}>
            {t(errors.receiptPrinter)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label id={`${titleId}-card-label`} htmlFor={`${titleId}-card`}>
          {t("registers.form.cardTerminal")}
        </label>
        <SearchableSelect
          id={`${titleId}-card`}
          label={t("registers.form.cardTerminal")}
          labelledBy={`${titleId}-card-label`}
          value={cardTerminalId}
          invalid={!!errors.cardTerminal}
          describedBy={errors.cardTerminal ? cardTerminalErrorId : undefined}
          options={terminalOptions}
          onChange={(id) => setValue("cardTerminalId", id)}
        />
        {errors.cardTerminal && (
          <p id={cardTerminalErrorId} className={styles.error}>
            {t(errors.cardTerminal)}
          </p>
        )}
      </div>
      {failed && (
        <p role="alert" className={styles.error}>
          {t(accountLockedRefusal ? "registers.refusal.accountLocked" : "common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "registers.form.saving" : "registers.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
