import { useCallback, useEffect, useId, useMemo, useRef, useState, type FormEvent } from "react";
import { useLocation, useNavigate, useParams } from "react-router";
import { ConflictError, ValidationError, createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import { AlertTriangleIcon } from "../../components/Icons";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { parseDecimal } from "../../components/decimal";
import { t, type MessageKey } from "../../i18n/de";
import { EanListField, type EanFieldError } from "./EanListField";
import { formatEuro } from "./formatEuro";
import { suggest } from "./priceSuggestion";
import type { ArticleDetails, ArticleInput } from "./types";
import styles from "./ArticleFormPage.module.css";

interface VendorOption {
  id: string;
  name: string;
  calculationFactor: number | string;
  isActive: boolean;
}

interface CategoryOption {
  id: string;
  displayName: string;
  isActive: boolean;
  isLeaf: boolean;
}

type FieldKey = "vendor" | "category" | "name" | "buyingPrice" | "sellingPrice";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

/** The values the User edits; prices stay text until they are validated. */
interface FormValues {
  vendorId: string;
  categoryId: string;
  name: string;
  buyingText: string;
  /** Only meaningful when `sellingTouched`; otherwise the field shows the suggestion. */
  sellingText: string;
  sellingTouched: boolean;
  eans: string[];
  generateCustomEan: boolean;
}

const EMPTY: FormValues = {
  vendorId: "",
  categoryId: "",
  name: "",
  buyingText: "",
  sellingText: "",
  sellingTouched: false,
  eans: [],
  generateCustomEan: false,
};

const MAX_NAME_LENGTH = 200;
const FIELD_ORDER: FieldKey[] = ["vendor", "category", "name", "buyingPrice", "sellingPrice"];
/** Server field name -> form field and the codes that have a German text. */
const SERVER_FIELDS: Record<string, { field: FieldKey; key: string; codes: readonly string[] }> = {
  name: { field: "name", key: "name", codes: ["required", "tooLong"] },
  vendorId: { field: "vendor", key: "vendor", codes: ["required", "inactive"] },
  categoryId: { field: "category", key: "category", codes: ["required", "inactive", "notLeaf"] },
  buyingPrice: {
    field: "buyingPrice",
    key: "price",
    codes: ["required", "format", "outOfRange", "tooManyDecimals"],
  },
  sellingPrice: {
    field: "sellingPrice",
    key: "price",
    codes: ["required", "format", "outOfRange", "tooManyDecimals"],
  },
};

const decimalText = (cents: number) => (cents / 100).toFixed(2).replace(".", ",");

/** The price in euros, or the message key for what is wrong with the text. */
function parsePrice(text: string): { value: number } | { error: MessageKey } {
  if (text.trim() === "") return { error: "articles.error.price.required" };
  const parsed = parseDecimal(text);
  if (!parsed) return { error: "articles.error.price.format" };
  if (parsed.decimals > 2) return { error: "articles.error.price.tooManyDecimals" };
  if (parsed.value < 0.01 || parsed.value > 99999.99) {
    return { error: "articles.error.price.outOfRange" };
  }
  return { value: parsed.value };
}

function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const errors: FieldErrors = {};
  for (const [name, codes] of Object.entries(serverErrors)) {
    const mapping = SERVER_FIELDS[name];
    const code = mapping && codes.find((c) => mapping.codes.includes(c));
    if (mapping && code) {
      errors[mapping.field] = `articles.error.${mapping.key}.${code}` as MessageKey;
    }
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

/** The server's EAN codes (`eans` and `eans[i]`) and the German texts they show at the field. */
const EAN_CODES: Record<string, MessageKey> = {
  invalidFormat: "articles.ean.error.format",
  invalidLength: "articles.ean.error.length",
  invalidCheckDigit: "articles.ean.error.checkDigit",
  duplicateInList: "articles.ean.error.duplicate",
  tooMany: "articles.ean.error.tooMany",
  customLimit: "articles.ean.error.customLimit",
};

function mapEanErrors(serverErrors: Record<string, string[]>): EanFieldError | null {
  for (const [name, codes] of Object.entries(serverErrors)) {
    if (name !== "eans" && !/^eans\[\d+\]$/.test(name)) continue;
    const key = codes.map((code) => EAN_CODES[code]).find(Boolean);
    if (key) return { kind: "text", key };
  }
  return null;
}

/** A 409 for an EAN: already carried by another article, or no custom EAN left. */
function mapEanConflict(error: ConflictError): EanFieldError | null {
  if (error.code === "eanAssigned" && error.ean && error.article) {
    return { kind: "assigned", ean: error.ean, article: error.article };
  }
  if (error.code === "customRangeExhausted") {
    return { kind: "text", key: "articles.ean.error.exhausted" };
  }
  return null;
}

type Lists =
  | { status: "loading" }
  | { status: "ready"; vendors: VendorOption[]; categories: CategoryOption[] }
  | { status: "error" };

/** Create (`/neu`) and edit (`/:id/bearbeiten`) of an article. */
export function ArticleFormPage() {
  const { id } = useParams();
  if (id) {
    // Edit mode (US4) renders the same form with the loaded article.
    return <h1>{t("articles.edit.title")}</h1>;
  }
  return <CreateArticle />;
}

function CreateArticle() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [lists, setLists] = useState<Lists>({ status: "loading" });
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.getJson<VendorOption[]>("/api/vendors"),
      api.getJson<CategoryOption[]>("/api/categories"),
    ]).then(
      ([vendors, categories]) => {
        if (!cancelled) setLists({ status: "ready", vendors, categories });
      },
      () => {
        if (!cancelled) setLists({ status: "error" });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api]);

  const create = async (input: ArticleInput) => {
    try {
      const { data } = await api.send<ArticleDetails>("POST", "/api/articles", { body: input });
      setMessage({
        tone: "success",
        text: t("articles.created", { name: data?.name ?? input.name ?? "" }),
      });
      return { kind: "saved" } as const;
    } catch (error) {
      if (error instanceof ValidationError)
        return { kind: "invalid", errors: error.errors } as const;
      if (error instanceof ConflictError) return { kind: "conflict", error } as const;
      return { kind: "failed" } as const;
    }
  };

  return (
    <section className={styles.page}>
      <h1>{t("articles.new.title")}</h1>
      {lists.status === "error" ? (
        <p role="alert" className={styles.error}>
          {t("error.network.body")}
        </p>
      ) : (
        <ArticleForm
          vendors={lists.status === "ready" ? lists.vendors : []}
          categories={lists.status === "ready" ? lists.categories : []}
          initial={EMPTY}
          keepAfterSave={(values) => ({
            ...EMPTY,
            vendorId: values.vendorId,
            categoryId: values.categoryId,
          })}
          onSubmit={create}
        />
      )}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}

type SubmitResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict"; error: ConflictError }
  | { kind: "failed" };

interface ArticleFormProps {
  vendors: VendorOption[];
  categories: CategoryOption[];
  initial: FormValues;
  /** Create: the values the form starts over with after a save (vendor and category stay). */
  keepAfterSave: (saved: FormValues) => FormValues;
  onSubmit: (input: ArticleInput) => Promise<SubmitResult>;
}

function ArticleForm({ vendors, categories, initial, keepAfterSave, onSubmit }: ArticleFormProps) {
  const navigate = useNavigate();
  const location = useLocation();
  const [values, setValues] = useState<FormValues>(initial);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [eanError, setEanError] = useState<EanFieldError | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  const mounted = useRef(true);
  const vendorRef = useRef<HTMLSelectElement>(null);
  const categoryRef = useRef<HTMLSelectElement>(null);
  const nameRef = useRef<HTMLInputElement>(null);
  const buyingRef = useRef<HTMLInputElement>(null);
  const sellingRef = useRef<HTMLInputElement>(null);
  const eansRef = useRef<HTMLInputElement>(null);
  const baseId = useId();
  const idOf = (suffix: string) => `${baseId}-${suffix}`;

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const activeVendors = vendors.filter((vendor) => vendor.isActive);
  const leaves = categories.filter((category) => category.isActive && category.isLeaf);
  const vendor = vendors.find((v) => v.id === values.vendorId);
  const hasVendor = vendor !== undefined;

  const buying = parsePrice(values.buyingText);
  const factorHundredths = vendor ? Math.round(Number(vendor.calculationFactor) * 100) : 0;
  const suggestion =
    hasVendor && "value" in buying
      ? suggest(Math.round(buying.value * 100), factorHundredths)
      : null;
  const suggestedText = typeof suggestion === "number" ? decimalText(suggestion) : null;
  const sellingText = values.sellingTouched ? values.sellingText : (suggestedText ?? "");
  const selling = parsePrice(sellingText);
  const belowBuying = "value" in buying && "value" in selling && selling.value < buying.value;

  const update = (patch: Partial<FormValues>) => setValues((current) => ({ ...current, ...patch }));

  const focusFirst = (found: FieldErrors) => {
    const first = FIELD_ORDER.find((field) => found[field]);
    // Wait for aria-invalid to render before moving focus.
    const target = {
      vendor: vendorRef,
      category: categoryRef,
      name: nameRef,
      buyingPrice: buyingRef,
      sellingPrice: sellingRef,
    }[first ?? "vendor"];
    if (first) queueMicrotask(() => target.current?.focus());
  };

  const validate = (): { errors: FieldErrors; input?: ArticleInput } => {
    const found: FieldErrors = {};
    const name = values.name.trim();
    if (!values.vendorId) found.vendor = "articles.error.vendor.required";
    if (!values.categoryId) found.category = "articles.error.category.required";
    if (name === "") found.name = "articles.error.name.required";
    else if (name.length > MAX_NAME_LENGTH) found.name = "articles.error.name.tooLong";
    if (hasVendor) {
      if ("error" in buying) found.buyingPrice = buying.error;
      if ("error" in selling) found.sellingPrice = selling.error;
    }
    if (Object.keys(found).length > 0 || !("value" in buying) || !("value" in selling)) {
      return { errors: found };
    }
    return {
      errors: found,
      input: {
        name,
        vendorId: values.vendorId,
        categoryId: values.categoryId,
        buyingPrice: buying.value,
        sellingPrice: selling.value,
        eans: values.eans,
        generateCustomEan: values.generateCustomEan,
      },
    };
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (savingRef.current) return;
    setFailed(false);
    setEanError(null);
    const { errors: found, input } = validate();
    setErrors(found);
    if (!input) {
      focusFirst(found);
      return;
    }
    savingRef.current = true;
    setSaving(true);
    let result: SubmitResult;
    try {
      result = await onSubmit(input);
    } catch {
      result = { kind: "failed" };
    }
    savingRef.current = false;
    if (!mounted.current) return;
    setSaving(false);
    if (result.kind === "saved") {
      setValues(keepAfterSave(values));
      queueMicrotask(() => nameRef.current?.focus());
      return;
    }
    const serverErrors = result.kind === "invalid" ? mapServerErrors(result.errors) : null;
    const serverEan =
      result.kind === "invalid"
        ? mapEanErrors(result.errors)
        : result.kind === "conflict"
          ? mapEanConflict(result.error)
          : null;
    if (serverErrors || serverEan) {
      setErrors(serverErrors ?? {});
      setEanError(serverEan);
      if (serverErrors) focusFirst(serverErrors);
      else queueMicrotask(() => eansRef.current?.focus());
    } else {
      setFailed(true);
    }
  };

  const cancel = () => {
    // One step back when the page was reached inside the app, else the list.
    if (location.key === "default") void navigate("/artikelverwaltung/artikel");
    else void navigate(-1);
  };

  const describedBy = (field: FieldKey, ...extra: (string | false)[]) => {
    const ids = [...extra, errors[field] && idOf(`${field}-error`)].filter(Boolean);
    return ids.length > 0 ? ids.join(" ") : undefined;
  };
  const error = (field: FieldKey) =>
    errors[field] && (
      <p id={idOf(`${field}-error`)} className={styles.error}>
        {t(errors[field])}
      </p>
    );

  return (
    <form noValidate className={styles.form} onSubmit={(event) => void submit(event)}>
      <div className={styles.field}>
        <label htmlFor={idOf("vendor")}>{t("articles.form.vendor")}</label>
        <select
          ref={vendorRef}
          id={idOf("vendor")}
          value={values.vendorId}
          aria-invalid={errors.vendor ? true : undefined}
          aria-describedby={describedBy("vendor")}
          onChange={(event) => update({ vendorId: event.target.value })}
        >
          <option value="">{t("articles.form.selectPlaceholder")}</option>
          {activeVendors.map((option) => (
            <option key={option.id} value={option.id}>
              {option.name}
            </option>
          ))}
        </select>
        {error("vendor")}
      </div>
      <div className={styles.field}>
        <label htmlFor={idOf("category")}>{t("articles.form.category")}</label>
        <select
          ref={categoryRef}
          id={idOf("category")}
          value={values.categoryId}
          aria-invalid={errors.category ? true : undefined}
          aria-describedby={describedBy("category")}
          onChange={(event) => update({ categoryId: event.target.value })}
        >
          <option value="">{t("articles.form.selectPlaceholder")}</option>
          {[...leaves]
            .sort((a, b) => a.displayName.localeCompare(b.displayName, "de"))
            .map((option) => (
              <option key={option.id} value={option.id}>
                {option.displayName}
              </option>
            ))}
        </select>
        {error("category")}
      </div>
      <div className={styles.field}>
        <label htmlFor={idOf("name")}>{t("articles.form.name")}</label>
        <input
          ref={nameRef}
          id={idOf("name")}
          type="text"
          autoComplete="off"
          value={values.name}
          aria-invalid={errors.name ? true : undefined}
          aria-describedby={describedBy("name")}
          onChange={(event) => update({ name: event.target.value })}
        />
        {error("name")}
      </div>
      <div className={styles.field}>
        <label htmlFor={idOf("buyingPrice")}>{t("articles.form.buyingPrice")}</label>
        <input
          ref={buyingRef}
          id={idOf("buyingPrice")}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          disabled={!hasVendor}
          value={values.buyingText}
          aria-invalid={errors.buyingPrice ? true : undefined}
          aria-describedby={describedBy("buyingPrice", !hasVendor && idOf("buyingPrice-hint"))}
          onChange={(event) => update({ buyingText: event.target.value })}
        />
        {!hasVendor && (
          <p id={idOf("buyingPrice-hint")} className={styles.hint}>
            {t("articles.form.buyingPrice.needsVendor")}
          </p>
        )}
        {error("buyingPrice")}
      </div>
      <div className={styles.field}>
        <label htmlFor={idOf("sellingPrice")}>{t("articles.form.sellingPrice")}</label>
        <input
          ref={sellingRef}
          id={idOf("sellingPrice")}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          disabled={!hasVendor}
          value={sellingText}
          aria-invalid={errors.sellingPrice ? true : undefined}
          aria-describedby={describedBy(
            "sellingPrice",
            !hasVendor && idOf("sellingPrice-hint"),
            hasVendor && !!suggestion && idOf("sellingPrice-suggestion"),
            belowBuying && idOf("sellingPrice-below"),
          )}
          onChange={(event) => update({ sellingText: event.target.value, sellingTouched: true })}
        />
        {!hasVendor && (
          <p id={idOf("sellingPrice-hint")} className={styles.hint}>
            {t("articles.form.buyingPrice.needsVendor")}
          </p>
        )}
        {typeof suggestion === "number" && (
          <div id={idOf("sellingPrice-suggestion")} className={styles.suggestion}>
            <p className={styles.hint}>
              {t("articles.form.sellingPrice.suggestion", {
                price: formatEuro(suggestion / 100),
                factor: (factorHundredths / 100).toFixed(2).replace(".", ","),
              })}
            </p>
            {sellingText !== suggestedText && (
              <button
                type="button"
                className={styles.textButton}
                onClick={() => update({ sellingTouched: false, sellingText: "" })}
              >
                {t("articles.form.sellingPrice.useSuggestion")}
              </button>
            )}
          </div>
        )}
        {typeof suggestion === "object" && suggestion !== null && (
          <p id={idOf("sellingPrice-suggestion")} className={styles.hint}>
            {t("articles.form.sellingPrice.exceedsMaximum")}
          </p>
        )}
        {belowBuying && (
          <p id={idOf("sellingPrice-below")} className={styles.warning}>
            <AlertTriangleIcon size={16} />
            {t("articles.form.sellingPrice.belowBuying")}
          </p>
        )}
        {error("sellingPrice")}
      </div>
      <EanListField
        inputRef={eansRef}
        eans={values.eans}
        generateCustomEan={values.generateCustomEan}
        serverError={eanError}
        onChange={(next) => {
          setEanError(null);
          update(next);
        }}
      />
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" className={styles.primary} disabled={saving}>
          {t(saving ? "articles.form.saving" : "articles.form.save")}
        </button>
        <button type="button" onClick={cancel}>
          {t("articles.form.cancel")}
        </button>
      </div>
    </form>
  );
}
