import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { NotFoundError } from "../../../api/client";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import { ViewState } from "../../../components/ViewState";
import { parsePercent } from "./discountLevelFormat";
import type { DiscountLevelDetails, DiscountLevelInput, SubmitResult } from "./useDiscountLevels";

export type { DiscountLevelInput, SubmitResult };

export interface DiscountLevelFormDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Edit mode: the level to edit. */
  levelId?: string;
  /** Called on cancel/Esc, after a successful save and when the level is gone. */
  onClose: () => void;
  /** `etag` is passed in edit mode (sent as If-Match). */
  onSubmit: (input: DiscountLevelInput, etag?: string) => Promise<SubmitResult>;
  /** Edit mode: reads the level; rejects with NotFoundError when it is gone. */
  loadLevel?: (id: string) => Promise<DiscountLevelDetails>;
  /** Edit mode: the level does not exist any more (called before `onClose`). */
  onGone?: () => void;
}

type FieldKey = "name" | "percent";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

const MAX_NAME_LENGTH = 100;
const SERVER_FIELDS: Record<string, FieldKey> = { name: "name", percent: "percent" };
const FIELD_ERROR_KEYS: Record<FieldKey, readonly string[]> = {
  name: ["required", "tooLong", "duplicate"],
  percent: ["required", "outOfRange", "tooManyDecimals"],
};
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

/** The percentage as it is typed in the field: German decimal comma, no trailing zeros. */
export function percentText(value: number): string {
  return value.toLocaleString("de-DE", { maximumFractionDigits: 2 });
}

function validate(
  name: string,
  percentValue: string,
): { errors: FieldErrors; input?: DiscountLevelInput } {
  const errors: FieldErrors = {};
  const trimmedName = name.trim();
  if (trimmedName === "") {
    errors.name = "discountLevels.error.name.required";
  } else if (trimmedName.length > MAX_NAME_LENGTH) {
    errors.name = "discountLevels.error.name.tooLong";
  }
  const percent = parsePercent(percentValue);
  if (percent === null) {
    errors.percent = "discountLevels.error.percent.required";
  } else if (/[.,]\d{3,}$/.test(percentValue.trim())) {
    errors.percent = "discountLevels.error.percent.tooManyDecimals";
  } else if (percent < 0 || percent > 100) {
    errors.percent = "discountLevels.error.percent.outOfRange";
  }
  if (errors.name || errors.percent || percent === null) {
    return { errors };
  }
  return { errors, input: { name: trimmedName, percent } };
}

function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const errors: FieldErrors = {};
  for (const [field, codes] of Object.entries(serverErrors)) {
    const key = SERVER_FIELDS[field];
    const code = codes.find((c) => key && FIELD_ERROR_KEYS[key].includes(c));
    if (key && code) {
      errors[key] = `discountLevels.error.${key}.${code}` as MessageKey;
    }
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

/** Native dialog for adding a level ("Neue Rabattstufe") or editing name and percentage. */
export function DiscountLevelFormDialog({
  open,
  mode,
  levelId,
  onClose,
  onSubmit,
  loadLevel,
  onGone,
}: DiscountLevelFormDialogProps) {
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
        (mode === "edit" && levelId !== undefined && loadLevel ? (
          <EditDiscountLevel
            levelId={levelId}
            titleId={titleId}
            onClose={onClose}
            onSubmit={onSubmit}
            loadLevel={loadLevel}
            onGone={onGone}
          />
        ) : (
          <DiscountLevelForm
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

interface EditDiscountLevelProps {
  levelId: string;
  titleId: string;
  onClose: () => void;
  onSubmit: (input: DiscountLevelInput, etag?: string) => Promise<SubmitResult>;
  loadLevel: (id: string) => Promise<DiscountLevelDetails>;
  onGone?: () => void;
}

interface Loaded {
  details: DiscountLevelDetails;
  /** Bumped on every re-read after a 412; resets the form values. */
  version: number;
  conflict: boolean;
}

/** Edit mode: loads the level, then renders the form; a 412 re-reads it and shows the current values. */
function EditDiscountLevel({
  levelId,
  titleId,
  onClose,
  onSubmit,
  loadLevel,
  onGone,
}: EditDiscountLevelProps) {
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const mounted = useRef(true);
  const loadRef = useRef(loadLevel);
  const goneRef = useRef(onGone);
  const closeRef = useRef(onClose);
  useEffect(() => {
    loadRef.current = loadLevel;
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
    loadRef.current(levelId).then(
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
  }, [levelId]);

  if (!loaded) {
    return (
      <div>
        <h2 id={titleId} className={styles.title}>
          {t("discountLevels.form.editTitle")}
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

  const { details, version, conflict } = loaded;

  const submit = async (input: DiscountLevelInput): Promise<SubmitResult> => {
    const result = await onSubmit(input, details.etag);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      try {
        const fresh = await loadLevel(levelId);
        if (mounted.current) {
          setLoaded({ details: fresh, version: version + 1, conflict: true });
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
    <DiscountLevelForm
      mode="edit"
      version={version}
      titleId={titleId}
      onCancel={onClose}
      onSubmit={submit}
      onSaved={onClose}
      initial={{ name: details.level.name, percentText: percentText(details.level.percent) }}
      initialConflict={conflict}
    />
  );
}

interface DiscountLevelFormProps {
  mode: "add" | "edit";
  titleId: string;
  onCancel: () => void;
  onSubmit: (input: DiscountLevelInput) => Promise<SubmitResult>;
  onSaved: () => void;
  initial?: { name: string; percentText: string };
  /** Edit mode: when it changes, the fields are replaced by `initial` (after a 412 re-read). */
  version?: number;
  /** Shows `discountLevels.conflict` above the fields until the next save. */
  initialConflict?: boolean;
}

/** Mounted only while the dialog is open, so every opening starts with empty (add) or loaded fields. */
function DiscountLevelForm({
  mode,
  titleId,
  onCancel,
  onSubmit,
  onSaved,
  initial,
  version = 0,
  initialConflict = false,
}: DiscountLevelFormProps) {
  const [name, setName] = useState(initial?.name ?? "");
  const [percentValue, setPercentValue] = useState(initial?.percentText ?? "");
  const [conflict, setConflict] = useState(initialConflict);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [failed, setFailed] = useState(false);
  const [seenVersion, setSeenVersion] = useState(version);
  if (seenVersion !== version) {
    setSeenVersion(version);
    setName(initial?.name ?? "");
    setPercentValue(initial?.percentText ?? "");
    setConflict(initialConflict);
    setErrors({});
    setFailed(false);
  }
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const percentRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const nameErrorId = useId();
  const percentErrorId = useId();
  const percentHintId = useId();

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
    queueMicrotask(() => (found.name ? nameRef.current : percentRef.current)?.focus());
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    setConflict(false);
    const { errors: clientErrors, input } = validate(name, percentValue);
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
      // The edit wrapper re-reads and resets the fields, or closes the dialog.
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
        {t(mode === "add" ? "discountLevels.form.addTitle" : "discountLevels.form.editTitle")}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {t("discountLevels.conflict")}
        </p>
      )}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("discountLevels.form.name")}</label>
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
        <label htmlFor={`${titleId}-percent`}>{t("discountLevels.form.percent")}</label>
        <input
          ref={percentRef}
          id={`${titleId}-percent`}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={percentValue}
          aria-invalid={errors.percent ? true : undefined}
          aria-describedby={errors.percent ? `${percentHintId} ${percentErrorId}` : percentHintId}
          onChange={(event) => setPercentValue(event.target.value)}
        />
        <p id={percentHintId} className={styles.hint}>
          {t("discountLevels.form.percentHint")}
        </p>
        {errors.percent && (
          <p id={percentErrorId} className={styles.error}>
            {t(errors.percent)}
          </p>
        )}
      </div>
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "discountLevels.form.saving" : "discountLevels.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
