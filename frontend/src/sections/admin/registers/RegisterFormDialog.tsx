import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { NotFoundError } from "../../../api/client";
import styles from "../../../components/FormDialog.module.css";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { t, type MessageKey } from "../../../i18n/de";
import { formatAccountLabel, type AccountKind } from "../proceedsAccounts/accountNumber";
import type { RegisterWriteResult } from "./registerResource";
import { ViewState } from "../../../components/ViewState";
import {
  cardTerminalStatusText,
  type CardTerminalStatus,
} from "../cardTerminals/cardTerminalStatus";

/** The values the form submits (names trimmed by the form). `cardTerminalId` is null for "Kein Kartenterminal". */
export interface RegisterFormValues {
  name: string;
  locationId: string;
  accountId: string;
  cardTerminalId: string | null;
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
  /** Edit mode: reads the register; rejects with NotFoundError when it is gone. */
  loadRegister?: (id: string) => Promise<EditableRegister>;
  /** Edit mode: the register does not exist any more (called before `onClose`). */
  onGone?: () => void;
}

type FieldKey = "name" | "location" | "account" | "cardTerminal";

/** The form state before validation; `cardTerminalId` is "" for "Kein Kartenterminal". */
interface Draft {
  name: string;
  locationId: string;
  accountId: string;
  cardTerminalId: string;
}
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

const MAX_NAME_LENGTH = 100;
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

function validate(values: Draft): {
  errors: FieldErrors;
  values?: RegisterFormValues;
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
        values: {
          name,
          locationId: values.locationId,
          accountId: values.accountId,
          cardTerminalId: values.cardTerminalId === "" ? null : values.cardTerminalId,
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
  loadRegister,
  onGone,
}: RegisterFormDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      dialog.querySelector<HTMLElement>("input")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key !== "Tab") {
      return;
    }
    const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) {
      return;
    }
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) {
          onClose();
        }
      }}
    >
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
  loadRegister: (id: string) => Promise<EditableRegister>;
  onGone?: () => void;
}

interface Loaded {
  register: EditableRegister;
  /** Bumped on every re-read after a 412; remounts the form values. */
  version: number;
  conflict: boolean;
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
  loadRegister,
  onGone,
}: EditRegisterProps) {
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const mounted = useRef(true);
  const loadRef = useRef(loadRegister);
  const goneRef = useRef(onGone);
  const closeRef = useRef(onClose);
  useEffect(() => {
    loadRef.current = loadRegister;
    goneRef.current = onGone;
    closeRef.current = onClose;
  });

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const gone = () => {
    goneRef.current?.();
    closeRef.current();
  };

  useEffect(() => {
    let cancelled = false;
    loadRef.current(registerId).then(
      (register) => {
        if (!cancelled) {
          setLoaded({ register, version: 0, conflict: false });
        }
      },
      (error: unknown) => {
        if (cancelled) {
          return;
        }
        if (error instanceof NotFoundError) {
          gone();
        } else {
          setLoadFailed(true);
        }
      },
    );
    return () => {
      cancelled = true;
    };
    // Only when the dialog opens for another register.
  }, [registerId]);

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

  const { register, version, conflict } = loaded;

  const submit = async (values: RegisterFormValues): Promise<RegisterWriteResult> => {
    const result = await onSubmit(values, registerId, register.etag);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      try {
        const fresh = await loadRegister(registerId);
        if (mounted.current) {
          setLoaded({ register: fresh, version: version + 1, conflict: true });
        }
      } catch (error) {
        if (error instanceof NotFoundError) {
          gone();
          return { kind: "gone" };
        }
        return { kind: "failed" };
      }
    }
    return result;
  };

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
  initial,
  initialConflict = false,
}: RegisterFormProps) {
  const [name, setName] = useState(initial?.name ?? "");
  const [locationId, setLocationId] = useState(initial?.location.id ?? "");
  const [accountId, setAccountId] = useState(initial?.account.id ?? "");
  const [cardTerminalId, setCardTerminalId] = useState(initial?.cardTerminal?.id ?? "");
  const [locations, setLocations] = useState<LocationOption[]>([]);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [terminals, setTerminals] = useState<CardTerminalOption[]>([]);
  const [conflict, setConflict] = useState(initialConflict);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [failed, setFailed] = useState<MessageKey | null>(null);
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const nameErrorId = useId();
  const locationErrorId = useId();
  const accountErrorId = useId();
  const accountHintId = useId();
  const cardTerminalErrorId = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const initialLocationId = initial?.location.id;
  const initialAccountId = initial?.account.id;
  const initialCardTerminal = initial?.cardTerminal ?? null;
  // The card terminals load on their own: a failure leaves only "Kein Kartenterminal" and does not block the form.
  useEffect(() => {
    let cancelled = false;
    loadCardTerminals().then(
      (all) => {
        if (!cancelled) setTerminals(all);
      },
      () => {
        // Only "Kein Kartenterminal" is offered; saving keeps the register's terminal unchanged.
      },
    );
    return () => {
      cancelled = true;
    };
  }, [loadCardTerminals]);
  // Only active locations and accounts are offered; the one the register has already stays selectable.
  useEffect(() => {
    let cancelled = false;
    Promise.all([loadLocations(), loadAccounts()]).then(
      ([all, assets]) => {
        if (cancelled) return;
        setLocations(all.filter((l) => l.isActive || l.id === initialLocationId));
        setAccounts(assets.filter((a) => a.isActive || a.id === initialAccountId));
      },
      () => {
        // The selects stay empty; saving then reports the failure.
      },
    );
    return () => {
      cancelled = true;
    };
  }, [loadLocations, loadAccounts, initialLocationId, initialAccountId]);

  const inactive = (text: string) => `${text} (${t("common.status.inactive")})`;
  const locationOptions = locations.map((l) => ({
    value: l.id,
    label: l.isActive ? l.name : inactive(l.name),
  }));
  const accountOptions = accounts.map((a) => {
    const label = formatAccountLabel(a.accountNumber, a.name);
    return { value: a.id, label: a.isActive ? label : inactive(label) };
  });
  const accountLocked = mode === "edit" && initial?.hasTransactions === true;
  // The register's own terminal stays selectable even when it is no longer active.
  const terminalChoices =
    initialCardTerminal && !terminals.some((terminal) => terminal.id === initialCardTerminal.id)
      ? [...terminals, initialCardTerminal]
      : terminals;
  const terminalOptions = [
    { value: "", label: t("registers.form.noCardTerminal") },
    ...terminalChoices.map((terminal) => ({
      value: terminal.id,
      label: t("cardTerminals.option", {
        name: terminal.name,
        status: cardTerminalStatusText(terminal.status),
      }),
    })),
  ];

  const focusFirstInvalid = (found: FieldErrors) => {
    // Wait for aria-invalid to render before moving focus.
    queueMicrotask(() => {
      const target = found.name
        ? nameRef.current
        : (document.getElementById(`${titleId}-location`) ??
          document.getElementById(`${titleId}-account`));
      target?.focus();
    });
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(null);
    setConflict(false);
    const { errors: clientErrors, values } = validate({
      name,
      locationId,
      accountId,
      cardTerminalId,
    });
    setErrors(clientErrors);
    if (!values) {
      focusFirstInvalid(clientErrors);
      return;
    }
    setSaving(true);
    let result: RegisterWriteResult;
    try {
      result = await onSubmit(values);
    } catch {
      result = { kind: "failed" };
    }
    if (!mounted.current) {
      return;
    }
    setSaving(false);
    if (result.kind === "saved") {
      onSaved();
    } else if (result.kind === "conflict") {
      // The edit wrapper re-reads and remounts the values; the conflict text shows meanwhile.
      setConflict(true);
    } else if (result.kind === "gone") {
      // The edit wrapper closes the dialog.
    } else if (result.kind === "invalid") {
      const mapped = mapServerErrors(result.errors);
      if (mapped) {
        setErrors(mapped);
        focusFirstInvalid(mapped);
      } else {
        setFailed("common.saveFailed");
      }
    } else if (result.kind === "refused" && result.code === "accountLocked") {
      setFailed("registers.refusal.accountLocked");
    } else {
      setFailed("common.saveFailed");
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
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
          onChange={(event) => setName(event.target.value)}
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
          onChange={setLocationId}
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
          onChange={setAccountId}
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
          onChange={setCardTerminalId}
        />
        {errors.cardTerminal && (
          <p id={cardTerminalErrorId} className={styles.error}>
            {t(errors.cardTerminal)}
          </p>
        )}
      </div>
      {failed && (
        <p role="alert" className={styles.error}>
          {t(failed)}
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
