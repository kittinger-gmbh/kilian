import { useEffect, useRef, useState, type FormEvent } from "react";

/**
 * Outcome of a dialog's save call. `invalid` carries the server's field errors (field name ->
 * codes); `conflict` and `gone` are handled by the caller (re-read and remount, or close).
 */
export type FormResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "failed" }
  | { kind: "conflict" }
  | { kind: "gone" };

type FieldErrors<Key extends string, E> = Partial<Record<Key, E>>;

export interface FormStateOptions<Values, Input, Key extends string, E> {
  /** Field values at mount and after every `version` change. */
  initial: Values;
  /** When it changes, values, errors and flags are reset to `initial` (after a 412 re-read). */
  version?: number;
  /** Shows the conflict notice until the next submit. */
  initialConflict?: boolean;
  /** Client validation: field errors, plus the input to send when there are none. */
  validate: (values: Values) => { errors: FieldErrors<Key, E>; input?: Input };
  /** Maps the server's field errors; `null` when none of them belongs to a field. */
  mapServerErrors: (serverErrors: Record<string, string[]>) => FieldErrors<Key, E> | null;
  submit: (input: Input) => Promise<FormResult>;
  /** Called after a successful save. */
  onSaved: () => void;
  /** Moves focus to the first invalid field (called after the errors rendered). */
  focusFirstInvalid: (errors: FieldErrors<Key, E>) => void;
  /** Called at the start of every accepted submit, before validation (resets dialog-specific notices). */
  onSubmitStart?: () => void;
}

/**
 * Values, per-field errors, busy and failure state and the submit flow shared by the admin form
 * dialogs: validate on submit only, ignore submits while busy, map server errors to fields, ignore
 * results after unmount. The dialog keeps its markup, texts and refs.
 */
export function useFormState<Values extends object, Input, Key extends string, E>(
  options: FormStateOptions<Values, Input, Key, E>,
) {
  const { initial, version = 0, initialConflict = false } = options;
  const [values, setValues] = useState<Values>(initial);
  const [conflict, setConflict] = useState(initialConflict);
  const [errors, setErrors] = useState<FieldErrors<Key, E>>({});
  const [failed, setFailed] = useState(false);
  const [seenVersion, setSeenVersion] = useState(version);
  if (seenVersion !== version) {
    setSeenVersion(version);
    setValues(initial);
    setConflict(initialConflict);
    setErrors({});
    setFailed(false);
  }
  const [saving, setSaving] = useState(false);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  /** Sets one value; a function is called with the current value (for async updates). */
  const setValue = <K extends keyof Values>(
    key: K,
    value: Values[K] | ((current: Values[K]) => Values[K]),
  ) =>
    setValues((current) => ({
      ...current,
      [key]:
        typeof value === "function" ? (value as (c: Values[K]) => Values[K])(current[key]) : value,
    }));

  /** Removes the error of one field (an edit of that field answers it). */
  const clearError = (key: Key) =>
    setErrors((current) => {
      const next = { ...current };
      delete next[key];
      return next;
    });

  const focusFirstInvalid = (found: FieldErrors<Key, E>) => {
    // Wait for aria-invalid to render before moving focus.
    queueMicrotask(() => options.focusFirstInvalid(found));
  };

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    setConflict(false);
    options.onSubmitStart?.();
    const { errors: clientErrors, input } = options.validate(values);
    setErrors(clientErrors);
    if (input === undefined) {
      focusFirstInvalid(clientErrors);
      return;
    }
    setSaving(true);
    let result: FormResult;
    try {
      result = await options.submit(input);
    } catch {
      result = { kind: "failed" };
    }
    if (!mounted.current) {
      return;
    }
    setSaving(false);
    if (result.kind === "saved") {
      options.onSaved();
      return;
    }
    if (result.kind === "conflict" || result.kind === "gone") {
      // The caller re-reads and remounts the form, or closes the dialog.
      return;
    }
    const serverErrors = result.kind === "invalid" ? options.mapServerErrors(result.errors) : null;
    if (serverErrors) {
      setErrors(serverErrors);
      focusFirstInvalid(serverErrors);
    } else {
      setFailed(true);
    }
  };

  return { values, setValue, clearError, errors, failed, conflict, saving, handleSubmit };
}
