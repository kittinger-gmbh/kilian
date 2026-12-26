import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import styles from "../../../components/FormDialog.module.css";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { t, type MessageKey } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { ViewState } from "../../../components/ViewState";
import { mapServerErrors, validate, type Draft, type FieldKey } from "./categoryFormValidation";
import { useSession } from "../../../session/useSession";
import { useDialogShell, useEditLoader } from "../../../components/useDialogShell";
import { useFormState, type FormResult } from "../../../components/useFormState";

/** What the form submits: the parent only when adding a subcategory. */
export interface CategoryFormValues {
  name: string;
  /** `null` only for the built-in category, which has no account. */
  proceedsAccountId: string | null;
  parentId?: string;
  /** "Kein Kundenrabatt": no customer discount on this category and its subcategories. */
  noCustomerDiscount: boolean;
}

/** An active account offered in the select. */
export interface AccountOption {
  id: string;
  accountNumber: number;
  name: string;
}

/** The category as the edit dialog needs it (read from the server when the dialog opens). */
export interface EditableCategory {
  name: string;
  /** `null` only for the built-in category (feature 017). */
  proceedsAccount: { id: string; accountNumber: number; name: string; isActive: boolean } | null;
  parent: { id: string; displayName: string } | null;
  noCustomerDiscount: boolean;
  isBuiltIn: boolean;
  isCommission: boolean;
  etag: string;
}

/** The top-level category a subcategory is added to. */
export interface ParentCategory {
  id: string;
  name: string;
  proceedsAccount: { id: string; isActive: boolean } | null;
  /** "Kommissionsware": its subcategories may book on a Verrechnungskonto. */
  isBuiltIn?: boolean;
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
  /**
   * The active accounts by number (read when the dialog opens and after a refusal); with `withClearing`
   * Verrechnungskonten too.
   */
  loadAccounts: (withClearing: boolean) => Promise<AccountOption[]>;
  /** Edit mode: reads the category; rejects with NotFoundError when it is gone. */
  loadCategory?: (id: string) => Promise<EditableCategory>;
  /** Edit mode: the category does not exist any more (called before `onClose`). */
  onGone?: () => void;
  /** Add mode: the server refused the parent (inactive, gone, not top level); the list should refresh. */
  onParentUnavailable?: () => void;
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
  const { titleId, dialogProps } = useDialogShell(open, onClose);

  return (
    <dialog {...dialogProps} className={styles.dialog}>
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
  loadAccounts: (withClearing: boolean) => Promise<AccountOption[]>;
  loadCategory: (id: string) => Promise<EditableCategory>;
  onGone?: () => void;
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
  const { loaded, loadFailed, afterSubmit } = useEditLoader({
    id: categoryId,
    load: loadCategory,
    onGone,
    onClose,
  });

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

  const { data: category, version, conflict } = loaded;

  const submit = async (values: CategoryFormValues): Promise<CategorySubmitResult> =>
    afterSubmit(await onSubmit(values, category.etag), loaded);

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
      builtIn={category.isBuiltIn}
      commissionSub={category.isCommission && !category.isBuiltIn}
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
  loadAccounts: (withClearing: boolean) => Promise<AccountOption[]>;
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
  /** Edit mode of "Kommissionsware": only "Kein Kundenrabatt" can be changed. */
  builtIn?: boolean;
  /** Edit mode of a subcategory of "Kommissionsware"; in add mode the parent decides. */
  commissionSub?: boolean;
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
  builtIn = false,
  commissionSub = false,
}: CategoryFormProps) {
  const { hasPermission } = useSession();
  // "Kein Kundenrabatt" is an Admin setting (categories.manage); other holders see the stored value unchanged.
  const canSetDiscount = hasPermission("categories.manage");
  const [loadedOptions, setLoadedOptions] = useState<AccountOption[]>([]);
  const [parentGone, setParentGone] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const discountRef = useRef<HTMLInputElement>(null);
  const commission = mode === "add" ? (parent?.isBuiltIn ?? false) : commissionSub;
  const accountLabel = t(
    commission ? "categories.form.accountCommission" : "categories.form.account",
  );
  const mounted = useRef(true);
  const loadRef = useRef(loadAccounts);
  const parentRef = useRef(parent);
  const nameErrorId = useId();
  const accountErrorId = useId();
  const discountCheckId = useId();
  const discountHintId = useId();
  const { values, setValue, errors, failed, conflict, saving, handleSubmit } = useFormState<
    Draft,
    CategoryFormValues,
    FieldKey,
    MessageKey
  >({
    initial: {
      name: initialName,
      accountId: initialAccount?.id ?? "",
      noCustomerDiscount: initialNoCustomerDiscount,
    },
    version,
    initialConflict,
    validate: (v) => {
      // The built-in category keeps its name and has no account: there is nothing to check.
      if (builtIn) {
        return {
          errors: {},
          input: {
            name: initialName,
            proceedsAccountId: null,
            noCustomerDiscount: v.noCustomerDiscount,
          },
        };
      }
      const { errors: found, name: trimmed } = validate(v.name, v.accountId, commission);
      return {
        errors: found,
        input:
          trimmed === undefined
            ? undefined
            : {
                name: trimmed,
                proceedsAccountId: v.accountId,
                noCustomerDiscount: v.noCustomerDiscount,
                ...(mode === "add" && parent ? { parentId: parent.id } : {}),
              },
      };
    },
    mapServerErrors: (serverErrors) => {
      const mapped = mapServerErrors(serverErrors);
      if (!mapped) {
        return null;
      }
      if (mapped.accountRefused) {
        void reloadOptions(false);
      }
      if (mapped.parentRefused) {
        setParentGone(true);
        onParentUnavailable?.();
      }
      return mapped.errors;
    },
    submit: async (input): Promise<FormResult> => {
      const result = await onSubmit(input);
      // A refusal with articles closes too: the page shows its message in the status bar.
      return result.kind === "hasArticles" ? { kind: "saved" } : result;
    },
    onSaved,
    onSubmitStart: () => setParentGone(false),
    focusFirstInvalid: (found) =>
      // The searchable select has no ref: it is found by id.
      (found.name ? nameRef.current : document.getElementById(`${titleId}-account`))?.focus(),
  });
  const { name, accountId, noCustomerDiscount } = values;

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
      const accounts = await loadRef.current(commission);
      if (!mounted.current) {
        return;
      }
      setLoadedOptions(accounts);
      setValue("accountId", (current) => {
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
    if (builtIn) return;
    void reloadOptions(true);
    // Only when the form opens.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mode]);

  // Edit mode mounts after the dialog has opened (and remembered its opener); add mode is focused
  // by the dialog itself.
  useEffect(() => {
    if (mode === "edit") {
      (nameRef.current ?? discountRef.current)?.focus();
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
    <form noValidate onSubmit={(event) => void handleSubmit(event)}>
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
      {!builtIn && (
        <>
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
              onChange={(event) => setValue("name", event.target.value)}
            />
            {errors.name && (
              <p id={nameErrorId} className={styles.error}>
                {t(errors.name)}
              </p>
            )}
          </div>
          <div className={styles.field}>
            <label id={`${titleId}-account-label`} htmlFor={`${titleId}-account`}>
              {accountLabel}
            </label>
            <SearchableSelect
              id={`${titleId}-account`}
              label={accountLabel}
              labelledBy={`${titleId}-account-label`}
              placeholder={t("categories.form.accountChoose")}
              value={accountId}
              invalid={!!errors.account}
              describedBy={errors.account ? accountErrorId : undefined}
              options={options.map((option) => ({ value: option.id, label: option.label }))}
              onChange={(id) => setValue("accountId", id)}
            />
            {errors.account && (
              <p id={accountErrorId} className={styles.error}>
                {t(errors.account)}
              </p>
            )}
          </div>
        </>
      )}
      {canSetDiscount && (
        <div className={styles.field}>
          <label htmlFor={discountCheckId} className={styles.check}>
            <input
              ref={discountRef}
              id={discountCheckId}
              type="checkbox"
              checked={noCustomerDiscount}
              aria-describedby={discountHintId}
              onChange={(event) => setValue("noCustomerDiscount", event.target.checked)}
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
