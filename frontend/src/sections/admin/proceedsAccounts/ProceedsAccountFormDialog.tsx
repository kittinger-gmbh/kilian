import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactNode,
} from "react";
import { Link } from "react-router";
import { NotFoundError } from "../../../api/client";
import styles from "../../../components/FormDialog.module.css";
import { t, type MessageKey } from "../../../i18n/de";
import {
  accountKindOf,
  isOutOfRange,
  kindLabel,
  parseAccountNumber,
  type AccountKind,
} from "./accountNumber";
import { formatPercentage } from "../taxRates/formatPercentage";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { ViewState } from "../../../components/ViewState";

/** What the form submits: add sends number, name and (proceeds accounts only) tax rate; edit only the name. */
export interface ProceedsAccountFormValues {
  name: string;
  accountNumber?: number;
  taxRateId?: string;
}

/** An active tax rate offered in the add dialog. */
export interface TaxRateOption {
  id: string;
  percentage: number;
}

/** The account as the edit dialog needs it (read from the server when the dialog opens). */
export interface EditableAccount {
  accountNumber: number;
  name: string;
  kind: AccountKind;
  taxRate: { percentage: number; isActive: boolean } | null;
  etag: string;
}

/**
 * Outcome of the page's API call. `invalid` carries the server's field errors (field name -> codes);
 * `failed` is any other failure (network, unexpected status) and shows `common.saveFailed`.
 */
export type ProceedsAccountSubmitResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "failed" }
  /** Edit only: 412, the account changed since it was read. */
  | { kind: "conflict" }
  /** Edit only: 404, the account no longer exists. */
  | { kind: "gone" };

export interface ProceedsAccountFormDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Edit mode: the account to edit. */
  accountId?: string;
  /** Called on cancel/Esc, after a successful save and when the account is gone. */
  onClose: () => void;
  /** `etag` is passed in edit mode (sent as If-Match). */
  onSubmit: (
    values: ProceedsAccountFormValues,
    etag?: string,
  ) => Promise<ProceedsAccountSubmitResult>;
  /** Add mode: the active tax rates, highest first (read when the dialog opens and after a refusal). */
  loadTaxRates: () => Promise<TaxRateOption[]>;
  /** Edit mode: reads the account; rejects with NotFoundError when it is gone. */
  loadAccount?: (id: string) => Promise<EditableAccount>;
  /** Edit mode: the account does not exist any more (called before `onClose`). */
  onGone?: () => void;
}

type FieldKey = "number" | "name" | "taxRate";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

const MAX_NAME_LENGTH = 100;
// eslint-disable-next-line no-control-regex
const CONTROL_CHARACTERS = /[\u0000-\u001F\u007F]/;
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

function validate(
  mode: "add" | "edit",
  numberText: string,
  name: string,
  taxRateId: string,
): { errors: FieldErrors; values?: ProceedsAccountFormValues } {
  const errors: FieldErrors = {};
  const accountNumber = parseAccountNumber(numberText);
  if (mode === "add" && accountNumber === null) {
    errors.number = isOutOfRange(numberText) ? "accounts.range" : "proceedsAccounts.error.number";
  }
  const trimmed = name.trim();
  if (trimmed === "") {
    errors.name = "proceedsAccounts.error.name.required";
  } else if (trimmed.length > MAX_NAME_LENGTH) {
    errors.name = "proceedsAccounts.error.name.tooLong";
  } else if (CONTROL_CHARACTERS.test(trimmed)) {
    errors.name = "proceedsAccounts.error.name.invalidCharacters";
  }
  const kind = accountNumber === null ? null : accountKindOf(accountNumber);
  if (mode === "add" && kind === "proceeds" && taxRateId === "") {
    errors.taxRate = "proceedsAccounts.error.taxRate.required";
  }
  if (errors.number || errors.name || errors.taxRate) {
    return { errors };
  }
  return {
    errors,
    values:
      mode === "add"
        ? {
            accountNumber: accountNumber ?? undefined,
            name: trimmed,
            // Asset accounts take no tax rate (the server refuses one with `notAllowed`).
            taxRateId: kind === "proceeds" ? taxRateId : undefined,
          }
        : { name: trimmed },
  };
}

const NAME_CODES = ["required", "tooLong", "invalidCharacters", "duplicate"];

/** Maps the server's `{field: [codes]}` to field messages; `rateRefused` marks a stale tax rate. */
function mapServerErrors(serverErrors: Record<string, string[]>) {
  const errors: FieldErrors = {};
  let rateRefused = false;
  const number = serverErrors.accountNumber;
  if (number?.includes("duplicate")) {
    errors.number = "proceedsAccounts.error.number.duplicate";
  } else if (number?.includes("outOfRange")) {
    errors.number = "accounts.range";
  } else if (number?.some((c) => ["required", "invalidFormat"].includes(c))) {
    errors.number = "proceedsAccounts.error.number";
  }
  const nameCode = serverErrors.name?.find((c) => NAME_CODES.includes(c));
  if (nameCode) {
    errors.name = `proceedsAccounts.error.name.${nameCode}` as MessageKey;
  }
  const rate = serverErrors.taxRateId;
  if (rate?.some((c) => c === "notFound" || c === "inactive")) {
    errors.taxRate = "proceedsAccounts.error.taxRate.inactive";
    rateRefused = true;
  } else if (rate?.includes("required")) {
    errors.taxRate = "proceedsAccounts.error.taxRate.required";
  }
  return Object.keys(errors).length > 0 ? { errors, rateRefused } : null;
}

/** Native `<dialog>` for adding (number, name, tax rate) and editing (name only) a proceeds account. */
export function ProceedsAccountFormDialog({
  open,
  mode,
  accountId,
  onClose,
  onSubmit,
  loadTaxRates,
  loadAccount,
  onGone,
}: ProceedsAccountFormDialogProps) {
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
        (mode === "edit" && accountId !== undefined && loadAccount ? (
          <EditAccount
            accountId={accountId}
            titleId={titleId}
            onClose={onClose}
            onSubmit={onSubmit}
            loadTaxRates={loadTaxRates}
            loadAccount={loadAccount}
            onGone={onGone}
          />
        ) : (
          <AccountForm
            mode="add"
            titleId={titleId}
            onCancel={onClose}
            onSubmit={onSubmit}
            onSaved={onClose}
            loadTaxRates={loadTaxRates}
          />
        ))}
    </dialog>
  );
}

interface EditAccountProps {
  accountId: string;
  titleId: string;
  onClose: () => void;
  onSubmit: ProceedsAccountFormDialogProps["onSubmit"];
  loadTaxRates: () => Promise<TaxRateOption[]>;
  loadAccount: (id: string) => Promise<EditableAccount>;
  onGone?: () => void;
}

interface Loaded {
  account: EditableAccount;
  /** Bumped on every re-read after a 412; remounts the form values. */
  version: number;
  conflict: boolean;
}

/** Edit mode: loads the account, then renders the form; handles 412 by re-reading. */
function EditAccount({
  accountId,
  titleId,
  onClose,
  onSubmit,
  loadTaxRates,
  loadAccount,
  onGone,
}: EditAccountProps) {
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const mounted = useRef(true);
  const loadRef = useRef(loadAccount);
  const goneRef = useRef(onGone);
  const closeRef = useRef(onClose);
  useEffect(() => {
    loadRef.current = loadAccount;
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
    loadRef.current(accountId).then(
      (account) => {
        if (!cancelled) {
          setLoaded({ account, version: 0, conflict: false });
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
  }, [accountId]);

  if (!loaded) {
    return (
      <div>
        <h2 id={titleId} className={styles.title}>
          {t("proceedsAccounts.form.editTitle")}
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

  const { account, version, conflict } = loaded;

  const submit = async (
    values: ProceedsAccountFormValues,
  ): Promise<ProceedsAccountSubmitResult> => {
    const result = await onSubmit(values, account.etag);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      try {
        const fresh = await loadAccount(accountId);
        if (mounted.current) {
          setLoaded({ account: fresh, version: version + 1, conflict: true });
        }
        return result;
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
    <AccountForm
      mode="edit"
      version={version}
      titleId={titleId}
      onCancel={onClose}
      onSubmit={submit}
      onSaved={onClose}
      loadTaxRates={loadTaxRates}
      initialName={account.name}
      initialConflict={conflict}
      facts={
        <dl className={styles.facts}>
          <dt>{t("proceedsAccounts.form.number")}</dt>
          <dd>{account.accountNumber}</dd>
          <dt>{t("accounts.col.type")}</dt>
          <dd>{kindLabel(account.kind)}</dd>
          {account.kind === "proceeds" && (
            <>
              <dt>{t("proceedsAccounts.form.taxRate")}</dt>
              <dd>
                {account.taxRate ? formatPercentage(account.taxRate.percentage) : "–"}
                {account.taxRate &&
                  !account.taxRate.isActive &&
                  ` (${t("common.status.inactive")})`}
              </dd>
            </>
          )}
        </dl>
      }
    />
  );
}

interface AccountFormProps {
  mode: "add" | "edit";
  titleId: string;
  onCancel: () => void;
  onSubmit: (values: ProceedsAccountFormValues) => Promise<ProceedsAccountSubmitResult>;
  onSaved: () => void;
  loadTaxRates: () => Promise<TaxRateOption[]>;
  initialName?: string;
  /** Edit mode: when it changes, the name is replaced by `initialName` (after a 412 re-read). */
  version?: number;
  /** Shows `proceedsAccounts.conflict` above the fields until the next save. */
  initialConflict?: boolean;
  /** Edit mode: number and tax rate as read-only text. */
  facts?: ReactNode;
}

/** Mounted only while the dialog is open, so every opening starts empty (add) or loaded (edit). */
function AccountForm({
  mode,
  titleId,
  onCancel,
  onSubmit,
  onSaved,
  loadTaxRates,
  initialName = "",
  version = 0,
  initialConflict = false,
  facts,
}: AccountFormProps) {
  const [numberText, setNumberText] = useState("");
  const parsedNumber = parseAccountNumber(numberText);
  const liveKind = parsedNumber === null ? null : accountKindOf(parsedNumber);
  // Four digits outside both ranges are refused at once, before any submit.
  const liveRange = mode === "add" && isOutOfRange(numberText);
  const [name, setName] = useState(initialName);
  const [taxRateId, setTaxRateId] = useState("");
  const [options, setOptions] = useState<TaxRateOption[]>([]);
  const [conflict, setConflict] = useState(initialConflict);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [failed, setFailed] = useState(false);
  const [seenVersion, setSeenVersion] = useState(version);
  if (seenVersion !== version) {
    setSeenVersion(version);
    setName(initialName);
    setConflict(initialConflict);
    setErrors({});
    setFailed(false);
  }
  const [saving, setSaving] = useState(false);
  const numberRef = useRef<HTMLInputElement>(null);
  const nameRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const loadRef = useRef(loadTaxRates);
  const numberErrorId = useId();
  const numberHintId = useId();
  const nameErrorId = useId();
  const rateErrorId = useId();

  useEffect(() => {
    loadRef.current = loadTaxRates;
  });

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  /** Reads the active tax rates; a failure leaves the list as it is (saving then reports it). */
  const reloadOptions = async () => {
    try {
      const rates = await loadRef.current();
      if (mounted.current) {
        setOptions(rates);
        setTaxRateId((current) => (rates.some((r) => r.id === current) ? current : ""));
      }
    } catch {
      // Keep the options shown so far.
    }
  };

  useEffect(() => {
    if (mode === "add") {
      void reloadOptions();
    }
    // Only when the form opens.
  }, [mode]);

  // Edit mode mounts after the dialog has opened (and remembered its opener); add mode is focused
  // by the dialog itself.
  useEffect(() => {
    if (mode === "edit") {
      nameRef.current?.focus();
    }
  }, [mode, version]);

  const focusFirstInvalid = (found: FieldErrors) => {
    // Wait for aria-invalid to render before moving focus.
    queueMicrotask(() =>
      (found.number
        ? numberRef.current
        : found.name
          ? nameRef.current
          : document.getElementById(`${titleId}-rate`)
      )?.focus(),
    );
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    setConflict(false);
    const { errors: clientErrors, values } = validate(mode, numberText, name, taxRateId);
    setErrors(clientErrors);
    if (!values) {
      focusFirstInvalid(clientErrors);
      return;
    }
    setSaving(true);
    let result: ProceedsAccountSubmitResult;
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
      return;
    }
    if (result.kind === "conflict" || result.kind === "gone") {
      // The edit wrapper re-reads and remounts the values, or closes the dialog.
      return;
    }
    const mapped = result.kind === "invalid" ? mapServerErrors(result.errors) : null;
    if (mapped) {
      setErrors(mapped.errors);
      focusFirstInvalid(mapped.errors);
      if (mapped.rateRefused) {
        void reloadOptions();
      }
    } else {
      setFailed(true);
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t(mode === "add" ? "proceedsAccounts.form.addTitle" : "proceedsAccounts.form.editTitle")}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {t("proceedsAccounts.conflict")}
        </p>
      )}
      {mode === "add" ? (
        <div className={styles.field}>
          <label htmlFor={`${titleId}-number`}>{t("proceedsAccounts.form.number")}</label>
          <input
            ref={numberRef}
            id={`${titleId}-number`}
            type="text"
            inputMode="numeric"
            autoComplete="off"
            value={numberText}
            aria-invalid={errors.number || liveRange ? true : undefined}
            aria-describedby={
              errors.number || liveRange ? `${numberHintId} ${numberErrorId}` : numberHintId
            }
            onChange={(event) => setNumberText(event.target.value)}
          />
          <p id={numberHintId} className={styles.hint}>
            {t("proceedsAccounts.form.numberHint")}
          </p>
          {liveKind && <p className={styles.hint}>{kindLabel(liveKind)}</p>}
          {(liveRange || errors.number) && (
            <p id={numberErrorId} className={styles.error}>
              {t(liveRange ? "accounts.range" : (errors.number ?? "accounts.range"))}
            </p>
          )}
        </div>
      ) : (
        facts
      )}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("proceedsAccounts.form.name")}</label>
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
      {mode === "add" && liveKind === "proceeds" && (
        <div className={styles.field}>
          <label id={`${titleId}-rate-label`} htmlFor={`${titleId}-rate`}>
            {t("accounts.form.taxRate")}
          </label>
          <SearchableSelect
            id={`${titleId}-rate`}
            label={t("accounts.form.taxRate")}
            labelledBy={`${titleId}-rate-label`}
            placeholder={t("proceedsAccounts.form.taxRateChoose")}
            value={taxRateId}
            invalid={!!errors.taxRate}
            describedBy={errors.taxRate ? rateErrorId : undefined}
            options={options.map((rate) => ({
              value: rate.id,
              label: formatPercentage(rate.percentage),
            }))}
            onChange={setTaxRateId}
          />
          {options.length === 0 && (
            <p className={styles.hint}>
              {t("proceedsAccounts.needTaxRate")}{" "}
              <Link to="/admin/steuersaetze">{t("proceedsAccounts.toTaxRates")}</Link>
            </p>
          )}
          {errors.taxRate && (
            <p id={rateErrorId} className={styles.error}>
              {t(errors.taxRate)}
            </p>
          )}
        </div>
      )}
      {mode === "edit" && <p className={styles.hint}>{t("proceedsAccounts.form.readOnlyNote")}</p>}
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "proceedsAccounts.form.saving" : "proceedsAccounts.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
