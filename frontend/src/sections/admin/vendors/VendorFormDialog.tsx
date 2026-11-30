import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactNode,
} from "react";
import { NotFoundError } from "../../../api/client";
import { t, type MessageKey } from "../../../i18n/de";
import { formatCalculationFactor, parseCalculationFactor } from "./calculationFactor";
import type { VendorDetails } from "./useVendors";
import styles from "../../../components/FormDialog.module.css";
import { ViewState } from "../../../components/ViewState";

export interface VendorInput {
  name: string;
  calculationFactor: number;
}

/**
 * Outcome of the page's API call. `invalid` carries the server's field errors
 * (field name -> codes, as in `ValidationError.errors`); `failed` is any other failure
 * (network, unexpected status) and shows `vendors.saveFailed`.
 */
export type SubmitResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "failed" }
  /** Edit only: 412, the vendor changed since it was read. */
  | { kind: "conflict" }
  /** Edit only: 404, the vendor no longer exists. */
  | { kind: "gone" };

export interface VendorFormDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Edit mode: the vendor to edit. */
  vendorId?: string;
  /** Called on cancel/Esc, after a successful save and when the vendor is gone. */
  onClose: () => void;
  /** `etag` is passed in edit mode (sent as If-Match). */
  onSubmit: (input: VendorInput, etag?: string) => Promise<SubmitResult>;
  /** Edit mode: reads the vendor; rejects with NotFoundError when it is gone. */
  loadVendor?: (id: string) => Promise<VendorDetails>;
  /** Edit mode: the vendor does not exist any more (called before `onClose`). */
  onGone?: () => void;
}

type FieldKey = "name" | "factor";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

const MAX_NAME_LENGTH = 100;
const SERVER_FIELDS: Record<string, FieldKey> = { name: "name", calculationFactor: "factor" };
const FIELD_ERROR_KEYS: Record<FieldKey, readonly string[]> = {
  name: ["required", "tooLong", "invalidCharacters", "duplicate"],
  factor: ["required", "outOfRange", "tooManyDecimals"],
};
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

function validate(name: string, factorText: string): { errors: FieldErrors; input?: VendorInput } {
  const errors: FieldErrors = {};
  const trimmedName = name.trim();
  if (trimmedName === "") {
    errors.name = "vendors.error.name.required";
  } else if (trimmedName.length > MAX_NAME_LENGTH) {
    errors.name = "vendors.error.name.tooLong";
  }
  const factor = parseCalculationFactor(factorText);
  if (factor === null) {
    errors.factor = "vendors.error.factor.required";
  } else if (/[.,]\d{3,}$/.test(factorText.trim())) {
    errors.factor = "vendors.error.factor.tooManyDecimals";
  } else if (factor < 1 || factor > 9.99) {
    errors.factor = "vendors.error.factor.outOfRange";
  }
  if (errors.name || errors.factor || factor === null) {
    return { errors };
  }
  return { errors, input: { name, calculationFactor: factor } };
}

function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const errors: FieldErrors = {};
  for (const [field, codes] of Object.entries(serverErrors)) {
    const key = SERVER_FIELDS[field];
    const code = codes.find((c) => key && FIELD_ERROR_KEYS[key].includes(c));
    if (key && code) {
      errors[key] = `vendors.error.${key}.${code}` as MessageKey;
    }
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

export function VendorFormDialog({
  open,
  mode,
  vendorId,
  onClose,
  onSubmit,
  loadVendor,
  onGone,
}: VendorFormDialogProps) {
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
        (mode === "edit" && vendorId !== undefined && loadVendor ? (
          <EditVendor
            vendorId={vendorId}
            titleId={titleId}
            onClose={onClose}
            onSubmit={onSubmit}
            loadVendor={loadVendor}
            onGone={onGone}
          />
        ) : (
          <VendorForm
            mode="add"
            titleId={titleId}
            onCancel={onClose}
            onSubmit={onSubmit}
            onSaved={onClose}
          />
        ))}
    </dialog>
  );
}

interface EditVendorProps {
  vendorId: string;
  titleId: string;
  onClose: () => void;
  onSubmit: (input: VendorInput, etag?: string) => Promise<SubmitResult>;
  loadVendor: (id: string) => Promise<VendorDetails>;
  onGone?: () => void;
}

interface Loaded {
  details: VendorDetails;
  /** Bumped on every re-read after a 412; remounts the form. */
  version: number;
  conflict: boolean;
}

/** Edit mode: loads the vendor, then renders the form (with the status for inactive vendors); handles 412 by re-reading. */
function EditVendor({ vendorId, titleId, onClose, onSubmit, loadVendor, onGone }: EditVendorProps) {
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const mounted = useRef(true);
  const loadRef = useRef(loadVendor);
  const goneRef = useRef(onGone);
  const closeRef = useRef(onClose);
  useEffect(() => {
    loadRef.current = loadVendor;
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
    loadRef.current(vendorId).then(
      (details) => {
        if (!cancelled) {
          setLoaded({ details, version: 0, conflict: false });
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
  }, [vendorId]);

  if (!loaded) {
    return (
      <div>
        <h2 id={titleId} className={styles.title}>
          {t("vendors.form.editTitle")}
        </h2>
        {loadFailed ? (
          <ViewState kind="error" alert text={t("error.network.body")} />
        ) : (
          <ViewState kind="loading" />
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={onClose}>
            {t("vendors.form.cancel")}
          </button>
        </div>
      </div>
    );
  }

  const { details, version, conflict } = loaded;

  const submit = async (input: VendorInput): Promise<SubmitResult> => {
    const result = await onSubmit(input, details.etag);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      try {
        const fresh = await loadVendor(vendorId);
        if (mounted.current) {
          setLoaded({ details: fresh, version: version + 1, conflict: true });
        }
        // The form is remounted with the current values; nothing left to report.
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
    <VendorForm
      version={version}
      mode="edit"
      titleId={titleId}
      onCancel={onClose}
      onSubmit={submit}
      onSaved={onClose}
      initial={{
        name: details.vendor.name,
        factorText: formatCalculationFactor(details.vendor.calculationFactor),
      }}
      initialConflict={conflict}
      extra={!details.vendor.isActive ? <p>{t("vendors.form.statusInactive")}</p> : undefined}
    />
  );
}

interface VendorFormProps {
  mode: "add" | "edit";
  titleId: string;
  onCancel: () => void;
  onSubmit: (input: VendorInput) => Promise<SubmitResult>;
  onSaved: () => void;
  initial?: { name: string; factorText: string };
  /** Edit mode: when it changes, the fields are replaced by `initial` (after a 412 re-read). */
  version?: number;
  /** Shows `vendors.conflict` above the fields until the next save. */
  initialConflict?: boolean;
  /** Edit mode: the status for inactive vendors, rendered below the fields. */
  extra?: ReactNode;
}

/** Mounted only while the dialog is open, so every opening starts with empty (add) or loaded fields. */
function VendorForm({
  mode,
  titleId,
  onCancel,
  onSubmit,
  onSaved,
  initial,
  version = 0,
  initialConflict = false,
  extra,
}: VendorFormProps) {
  const [name, setName] = useState(initial?.name ?? "");
  const [factorText, setFactorText] = useState(initial?.factorText ?? "");
  const [conflict, setConflict] = useState(initialConflict);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [failed, setFailed] = useState(false);
  const [seenVersion, setSeenVersion] = useState(version);
  if (seenVersion !== version) {
    setSeenVersion(version);
    setName(initial?.name ?? "");
    setFactorText(initial?.factorText ?? "");
    setConflict(initialConflict);
    setErrors({});
    setFailed(false);
  }
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const factorRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const nameErrorId = useId();
  const factorErrorId = useId();
  const factorHintId = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  // Edit mode mounts after the dialog has opened (and remembered its opener); add mode is focused
  // by the dialog itself.
  useEffect(() => {
    if (mode === "edit") {
      nameRef.current?.focus();
    }
  }, [mode, version]);

  const focusFirstInvalid = (found: FieldErrors) => {
    // Wait for aria-invalid to render before moving focus.
    queueMicrotask(() => (found.name ? nameRef.current : factorRef.current)?.focus());
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    setConflict(false);
    const { errors: clientErrors, input } = validate(name, factorText);
    setErrors(clientErrors);
    if (!input) {
      focusFirstInvalid(clientErrors);
      return;
    }
    setSaving(true);
    let result: SubmitResult;
    try {
      result = await onSubmit(input);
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
      // The edit wrapper re-reads and remounts this form, or closes the dialog.
      return;
    }
    const serverErrors = result.kind === "invalid" ? mapServerErrors(result.errors) : null;
    if (serverErrors) {
      setErrors(serverErrors);
      focusFirstInvalid(serverErrors);
    } else {
      setFailed(true);
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t(mode === "add" ? "vendors.form.addTitle" : "vendors.form.editTitle")}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {t("vendors.conflict")}
        </p>
      )}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("vendors.form.name")}</label>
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
        <label htmlFor={`${titleId}-factor`}>{t("vendors.form.factor")}</label>
        <input
          ref={factorRef}
          id={`${titleId}-factor`}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={factorText}
          aria-invalid={errors.factor ? true : undefined}
          aria-describedby={errors.factor ? `${factorHintId} ${factorErrorId}` : factorHintId}
          onChange={(event) => setFactorText(event.target.value)}
        />
        <p id={factorHintId} className={styles.hint}>
          {t("vendors.form.factorHint")}
        </p>
        {errors.factor && (
          <p id={factorErrorId} className={styles.error}>
            {t(errors.factor)}
          </p>
        )}
      </div>
      {extra}
      {failed && (
        <p role="alert" className={styles.error}>
          {t("vendors.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "vendors.form.saving" : "vendors.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("vendors.form.cancel")}
        </button>
      </div>
    </form>
  );
}
