import {
  useEffect,
  useId,
  useMemo,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
  type ReactNode,
} from "react";
import { NotFoundError } from "../../../api/client";
import styles from "../../../components/FormDialog.module.css";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { t, type MessageKey } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { ViewState } from "../../../components/ViewState";
import { useSession } from "../../../session/useSession";

/** What the form submits: the parent only when adding a subcategory. */
export interface CategoryFormValues {
  name: string;
  proceedsAccountId: string;
  parentId?: string;
  /** "Kein Kundenrabatt": no customer discount on this category and its subcategories. */
  noCustomerDiscount: boolean;
}

/** An active proceeds account offered in the select. */
export interface AccountOption {
  id: string;
  accountNumber: number;
  name: string;
}

/** The category as the edit dialog needs it (read from the server when the dialog opens). */
export interface EditableCategory {
  name: string;
  proceedsAccount: { id: string; accountNumber: number; name: string; isActive: boolean };
  parent: { id: string; displayName: string } | null;
  noCustomerDiscount: boolean;
  etag: string;
}

/** The top-level category a subcategory is added to. */
export interface ParentCategory {
  id: string;
  name: string;
  proceedsAccount: { id: string; isActive: boolean };
}

/**
 * Outcome of the page's API call. `invalid` carries the server's field errors (field name -> codes);
 * `failed` is any other failure (network, unexpected status) and shows `common.saveFailed`.
 */
export type CategorySubmitResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "failed" }
  /** Edit only: 412, the category changed since it was read. */
  | { kind: "conflict" }
  /** Edit only: 404, the category no longer exists. */
  | { kind: "gone" }
  /** Add only: 409, the parent is a leaf with articles; the page shows the message (dialog closes). */
  | { kind: "hasArticles"; count: number };

export interface CategoryFormDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Add mode: the parent when a subcategory is added, `undefined` for a top-level category. */
  parent?: ParentCategory;
  /** Edit mode: the category to edit. */
  categoryId?: string;
  /** Called on cancel/Esc, after a successful save and when the category is gone. */
  onClose: () => void;
  /** `etag` is passed in edit mode (sent as If-Match). */
  onSubmit: (values: CategoryFormValues, etag?: string) => Promise<CategorySubmitResult>;
  /** The active accounts by number (read when the dialog opens and after a refusal). */
  loadAccounts: () => Promise<AccountOption[]>;
  /** Edit mode: reads the category; rejects with NotFoundError when it is gone. */
  loadCategory?: (id: string) => Promise<EditableCategory>;
  /** Edit mode: the category does not exist any more (called before `onClose`). */
  onGone?: () => void;
  /** Add mode: the server refused the parent (inactive, gone, not top level); the list should refresh. */
  onParentUnavailable?: () => void;
}

type FieldKey = "name" | "account";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

const MAX_NAME_LENGTH = 100;
// eslint-disable-next-line no-control-regex
const CONTROL_CHARACTERS = /[\u0000-\u001F\u007F]/;
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';
const NAME_CODES = ["required", "tooLong", "invalidCharacters", "duplicate"];

function validate(name: string, accountId: string): { errors: FieldErrors; name?: string } {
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
    errors.account = "categories.error.account.required";
  }
  return errors.name || errors.account ? { errors } : { errors, name: trimmed };
}

/** Maps the server's `{field: [codes]}` to field messages. */
function mapServerErrors(serverErrors: Record<string, string[]>) {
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
  } else if (account?.includes("required")) {
    errors.account = "categories.error.account.required";
  }
  return parentRefused || Object.keys(errors).length > 0
    ? { errors, accountRefused, parentRefused }
    : null;
}

/** Native `<dialog>` for adding a category or subcategory and for editing name and account. */
export function CategoryFormDialog({
  open,
  mode,
  parent,
  categoryId,
  onClose,
  onSubmit,
  loadAccounts,
  loadCategory,
  onGone,
  onParentUnavailable,
}: CategoryFormDialogProps) {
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
        (mode === "edit" && categoryId !== undefined && loadCategory ? (
          <EditCategory
            categoryId={categoryId}
            titleId={titleId}
            onClose={onClose}
            onSubmit={onSubmit}
            loadAccounts={loadAccounts}
            loadCategory={loadCategory}
            onGone={onGone}
          />
        ) : (
          <CategoryForm
            mode="add"
            titleId={titleId}
            parent={parent}
            onCancel={onClose}
            onSubmit={onSubmit}
            onSaved={onClose}
            loadAccounts={loadAccounts}
            onParentUnavailable={onParentUnavailable}
          />
        ))}
    </dialog>
  );
}

interface EditCategoryProps {
  categoryId: string;
  titleId: string;
  onClose: () => void;
  onSubmit: CategoryFormDialogProps["onSubmit"];
  loadAccounts: () => Promise<AccountOption[]>;
  loadCategory: (id: string) => Promise<EditableCategory>;
  onGone?: () => void;
}

interface Loaded {
  category: EditableCategory;
  /** Bumped on every re-read after a 412; resets the form values. */
  version: number;
  conflict: boolean;
}

/** Edit mode: loads the category, then renders the form; handles 412 by re-reading. */
function EditCategory({
  categoryId,
  titleId,
  onClose,
  onSubmit,
  loadAccounts,
  loadCategory,
  onGone,
}: EditCategoryProps) {
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const mounted = useRef(true);
  const loadRef = useRef(loadCategory);
  const goneRef = useRef(onGone);
  const closeRef = useRef(onClose);
  useEffect(() => {
    loadRef.current = loadCategory;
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
    loadRef.current(categoryId).then(
      (category) => {
        if (!cancelled) {
          setLoaded({ category, version: 0, conflict: false });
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
  }, [categoryId]);

  if (!loaded) {
    return (
      <div>
        <h2 id={titleId} className={styles.title}>
          {t("categories.form.editTitle")}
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

  const { category, version, conflict } = loaded;

  const submit = async (values: CategoryFormValues): Promise<CategorySubmitResult> => {
    const result = await onSubmit(values, category.etag);
    if (result.kind === "gone") {
      gone();
    } else if (result.kind === "conflict") {
      try {
        const fresh = await loadCategory(categoryId);
        if (mounted.current) {
          setLoaded({ category: fresh, version: version + 1, conflict: true });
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
    <CategoryForm
      mode="edit"
      version={version}
      titleId={titleId}
      onCancel={onClose}
      onSubmit={submit}
      onSaved={onClose}
      loadAccounts={loadAccounts}
      initialName={category.name}
      initialAccount={category.proceedsAccount}
      initialNoCustomerDiscount={category.noCustomerDiscount}
      initialConflict={conflict}
      parentText={category.parent?.displayName}
    />
  );
}

interface CategoryFormProps {
  mode: "add" | "edit";
  titleId: string;
  /** Add mode: the parent of a new subcategory. */
  parent?: ParentCategory;
  onCancel: () => void;
  onSubmit: (values: CategoryFormValues) => Promise<CategorySubmitResult>;
  /** Closes the dialog after a save and after a refusal because of articles (`hasArticles`). */
  onSaved: () => void;
  loadAccounts: () => Promise<AccountOption[]>;
  onParentUnavailable?: () => void;
  initialName?: string;
  /** Edit mode: the current account, kept selectable even when deactivated. */
  initialAccount?: EditableCategory["proceedsAccount"];
  /** Edit mode: the stored "Kein Kundenrabatt" value (the add form starts unchecked). */
  initialNoCustomerDiscount?: boolean;
  /** Edit mode: when it changes, the values are reset (after a 412 re-read). */
  version?: number;
  /** Shows `categories.conflict` above the fields until the next save. */
  initialConflict?: boolean;
  /** Edit mode of a subcategory: the parent's display name, shown as read-only text. */
  parentText?: string;
}

/** Mounted only while the dialog is open, so every opening starts empty (add) or loaded (edit). */
function CategoryForm({
  mode,
  titleId,
  parent,
  onCancel,
  onSubmit,
  onSaved,
  loadAccounts,
  onParentUnavailable,
  initialName = "",
  initialAccount,
  initialNoCustomerDiscount = false,
  version = 0,
  initialConflict = false,
  parentText,
}: CategoryFormProps) {
  const { hasPermission } = useSession();
  // "Kein Kundenrabatt" is an Admin setting (categories.manage); other holders see the stored value unchanged.
  const canSetDiscount = hasPermission("categories.manage");
  const [name, setName] = useState(initialName);
  const [accountId, setAccountId] = useState(initialAccount?.id ?? "");
  const [noCustomerDiscount, setNoCustomerDiscount] = useState(initialNoCustomerDiscount);
  const [loadedOptions, setLoadedOptions] = useState<AccountOption[]>([]);
  const [conflict, setConflict] = useState(initialConflict);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [failed, setFailed] = useState(false);
  const [parentGone, setParentGone] = useState(false);
  const [seenVersion, setSeenVersion] = useState(version);
  if (seenVersion !== version) {
    setSeenVersion(version);
    setName(initialName);
    setAccountId(initialAccount?.id ?? "");
    setNoCustomerDiscount(initialNoCustomerDiscount);
    setConflict(initialConflict);
    setErrors({});
    setFailed(false);
  }
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const loadRef = useRef(loadAccounts);
  const parentRef = useRef(parent);
  const nameErrorId = useId();
  const accountErrorId = useId();
  const discountCheckId = useId();
  const discountHintId = useId();

  useEffect(() => {
    loadRef.current = loadAccounts;
    parentRef.current = parent;
  });

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  /** Reads the active accounts; a failure leaves the options as they are (saving then reports it). */
  const reloadOptions = async (preselect: boolean) => {
    try {
      const accounts = await loadRef.current();
      if (!mounted.current) {
        return;
      }
      setLoadedOptions(accounts);
      setAccountId((current) => {
        if (initialAccount?.id === current || accounts.some((a) => a.id === current)) {
          return current;
        }
        // A subcategory starts with its parent's account when that is still active.
        const parentAccount = parentRef.current?.proceedsAccount;
        return preselect &&
          current === "" &&
          parentAccount?.isActive &&
          accounts.some((a) => a.id === parentAccount.id)
          ? parentAccount.id
          : "";
      });
    } catch {
      // Keep the options shown so far.
    }
  };

  useEffect(() => {
    void reloadOptions(true);
    // Only when the form opens.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mode]);

  // Edit mode mounts after the dialog has opened (and remembered its opener); add mode is focused
  // by the dialog itself.
  useEffect(() => {
    if (mode === "edit") {
      nameRef.current?.focus();
    }
  }, [mode, version]);

  /** The active accounts plus, in edit mode, the current one (labelled when deactivated). */
  const options = useMemo(() => {
    const list = loadedOptions.map((a) => ({
      id: a.id,
      number: a.accountNumber,
      label: formatAccountLabel(a.accountNumber, a.name),
    }));
    if (initialAccount && !list.some((o) => o.id === initialAccount.id)) {
      const label = formatAccountLabel(initialAccount.accountNumber, initialAccount.name);
      list.push({
        id: initialAccount.id,
        number: initialAccount.accountNumber,
        label: initialAccount.isActive
          ? label
          : t("categories.form.accountInactive", { account: label }),
      });
      list.sort((a, b) => a.number - b.number);
    }
    return list;
  }, [loadedOptions, initialAccount]);

  const focusFirstInvalid = (found: FieldErrors) => {
    // Wait for aria-invalid to render before moving focus. The searchable select has no ref: it is found by id.
    queueMicrotask(() =>
      (found.name ? nameRef.current : document.getElementById(`${titleId}-account`))?.focus(),
    );
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    setConflict(false);
    setParentGone(false);
    const { errors: clientErrors, name: trimmed } = validate(name, accountId);
    setErrors(clientErrors);
    if (trimmed === undefined) {
      focusFirstInvalid(clientErrors);
      return;
    }
    setSaving(true);
    let result: CategorySubmitResult;
    try {
      result = await onSubmit({
        name: trimmed,
        proceedsAccountId: accountId,
        noCustomerDiscount,
        ...(mode === "add" && parent ? { parentId: parent.id } : {}),
      });
    } catch {
      result = { kind: "failed" };
    }
    if (!mounted.current) {
      return;
    }
    setSaving(false);
    // A refusal with articles closes too: the page shows its message in the status bar.
    if (result.kind === "saved" || result.kind === "hasArticles") {
      onSaved();
      return;
    }
    if (result.kind === "conflict" || result.kind === "gone") {
      // The edit wrapper re-reads and resets the values, or closes the dialog.
      return;
    }
    const mapped = result.kind === "invalid" ? mapServerErrors(result.errors) : null;
    if (mapped) {
      setErrors(mapped.errors);
      focusFirstInvalid(mapped.errors);
      if (mapped.accountRefused) {
        void reloadOptions(false);
      }
      if (mapped.parentRefused) {
        setParentGone(true);
        onParentUnavailable?.();
      }
    } else {
      setFailed(true);
    }
  };

  const title =
    mode === "edit"
      ? t("categories.form.editTitle")
      : parent
        ? t("categories.form.addSubTitle", { parent: parent.name })
        : t("categories.form.addTitle");
  const readOnlyParent: ReactNode =
    mode === "add" && parent ? (
      <p className={styles.hint}>{t("categories.form.parent", { parent: parent.name })}</p>
    ) : mode === "edit" && parentText !== undefined ? (
      <>
        <p>{t("categories.form.parent", { parent: parentText })}</p>
        <p className={styles.hint}>{t("categories.form.parentReadOnly")}</p>
      </>
    ) : null;

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {title}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {t("categories.conflict")}
        </p>
      )}
      {parentGone && (
        <p role="alert" className={styles.error}>
          {t("categories.error.parent")}
        </p>
      )}
      {readOnlyParent}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("categories.form.name")}</label>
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
        <label id={`${titleId}-account-label`} htmlFor={`${titleId}-account`}>
          {t("categories.form.account")}
        </label>
        <SearchableSelect
          id={`${titleId}-account`}
          label={t("categories.form.account")}
          labelledBy={`${titleId}-account-label`}
          placeholder={t("categories.form.accountChoose")}
          value={accountId}
          invalid={!!errors.account}
          describedBy={errors.account ? accountErrorId : undefined}
          options={options.map((option) => ({ value: option.id, label: option.label }))}
          onChange={setAccountId}
        />
        {errors.account && (
          <p id={accountErrorId} className={styles.error}>
            {t(errors.account)}
          </p>
        )}
      </div>
      {canSetDiscount && (
        <div className={styles.field}>
          <label htmlFor={discountCheckId} className={styles.check}>
            <input
              id={discountCheckId}
              type="checkbox"
              checked={noCustomerDiscount}
              aria-describedby={discountHintId}
              onChange={(event) => setNoCustomerDiscount(event.target.checked)}
            />
            {t("categories.noCustomerDiscount")}
          </label>
          <p id={discountHintId} className={styles.hint}>
            {t("categories.noCustomerDiscount.hint")}
          </p>
        </div>
      )}
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "categories.form.saving" : "categories.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
