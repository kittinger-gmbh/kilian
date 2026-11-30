import { useCallback, useEffect, useId, useMemo, useRef, useState, type FormEvent } from "react";
import { Link, useLocation, useNavigate, useParams, useSearchParams } from "react-router";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
  type ApiClient,
} from "../../api/client";
import { useAuth } from "../../auth/authContext";
import { BackLink } from "../../components/BackLink";
import { DetailsPlaceholder } from "../../components/DetailsParts";
import { AlertTriangleIcon } from "../../components/Icons";
import { SearchableSelect } from "../../components/SearchableSelect";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { parseDecimal } from "../../components/decimal";
import { useDetails } from "../../components/useDetails";
import { t, type MessageKey } from "../../i18n/de";
import { movementName } from "../stock/movementName";
import type { MovementType } from "../stock/types";
import { EanListField, type EanFieldError } from "./EanListField";
import { normalise } from "./ean";
import { formatEuro } from "./formatEuro";
import { readArticle } from "./readArticle";
import { suggest } from "./priceSuggestion";
import type { ArticleDetails, ArticleInput } from "./types";
import styles from "./ArticleFormPage.module.css";
import { ViewState } from "../../components/ViewState";

const LIST = "/artikelverwaltung/artikel";
/** Where a delivery returns to after an article was created from it (research R10). */
const RETURN_PREFIX = "/start/lagerbewegungen/";

/** The delivery to return to, or null: only a path inside the movement pages, never another site or page. */
function returnPathOf(value: string | null): string | null {
  return value !== null &&
    value.startsWith(RETURN_PREFIX) &&
    !value.includes("..") &&
    !value.includes("//")
    ? value
    : null;
}

/** The name of the movement a delivery returns to ("Lieferung vom …"), for the info line; null while unknown or when there is none. */
function useMovementTitle(api: ApiClient, returnTo: string | null): string | null {
  const [title, setTitle] = useState<string | null>(null);
  useEffect(() => {
    if (returnTo === null) return;
    const id = returnTo.slice(RETURN_PREFIX.length).split(/[/?#]/)[0] ?? "";
    let cancelled = false;
    api
      .getJson<{ type: MovementType; created: { at: string } }>(
        `/api/stock-movements/${encodeURIComponent(id)}`,
      )
      .then(
        (movement) => {
          if (!cancelled) setTitle(movementName(movement.type, movement.created.at));
        },
        () => {
          if (!cancelled) setTitle(null);
        },
      );
    return () => {
      cancelled = true;
    };
  }, [api, returnTo]);
  return title;
}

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

type FieldKey =
  | "vendor"
  | "category"
  | "name"
  | "manufacturerNumber"
  | "buyingPrice"
  | "sellingPrice"
  | "valuation";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;

/** The values the User edits; prices stay text until they are validated. */
interface FormValues {
  vendorId: string;
  categoryId: string;
  name: string;
  manufacturerNumber: string;
  buyingText: string;
  /** Only meaningful when `sellingTouched`; otherwise the field shows the suggestion. */
  sellingText: string;
  sellingTouched: boolean;
  /** The optional valuation ("Bewertung", feature 007); empty when none is stored. */
  valuationText: string;
  eans: string[];
  generateCustomEan: boolean;
  /** The checked main EAN; null for an empty list (the field resolves it otherwise). */
  mainEan: string | null;
}

const EMPTY: FormValues = {
  vendorId: "",
  categoryId: "",
  name: "",
  manufacturerNumber: "",
  buyingText: "",
  sellingText: "",
  sellingTouched: false,
  valuationText: "",
  eans: [],
  generateCustomEan: false,
  mainEan: null,
};

const MAX_NAME_LENGTH = 200;
const MAX_MANUFACTURER_NUMBER_LENGTH = 50;
const FIELD_ORDER: FieldKey[] = [
  "vendor",
  "category",
  "name",
  "manufacturerNumber",
  "buyingPrice",
  "sellingPrice",
  "valuation",
];
/** Server field name -> form field and the codes that have a German text. */
const SERVER_FIELDS: Record<string, { field: FieldKey; key: string; codes: readonly string[] }> = {
  name: { field: "name", key: "name", codes: ["required", "tooLong"] },
  manufacturerNumber: {
    field: "manufacturerNumber",
    key: "manufacturerNumber",
    codes: ["tooLong"],
  },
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
  valuation: {
    field: "valuation",
    key: "valuation",
    codes: ["format", "outOfRange", "tooManyDecimals"],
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

/** The valuation in euros, `null` when none is typed, or the message key for what is wrong with the text (feature 007). */
function parseValuation(text: string): { value: number | null } | { error: MessageKey } {
  if (text.trim() === "") return { value: null };
  const parsed = parseDecimal(text);
  if (!parsed) return { error: "articles.error.valuation.format" };
  if (parsed.decimals > 2) return { error: "articles.error.valuation.tooManyDecimals" };
  if (parsed.value > 99999.99) return { error: "articles.error.valuation.outOfRange" };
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
    if (name === "mainEan" && codes.includes("notInList")) {
      return { kind: "text", key: "articles.ean.main.notInList" };
    }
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

/** The text of a refused manufacturer number with the article name as a link to its details. */
function AssignedNumberText({ owner }: { owner: { id: string; name: string } }) {
  // The name is cut out of the sentence so it can be rendered as a link.
  const [before, after] = t("articles.error.manufacturerNumber.assigned", {
    name: "\u0001",
  }).split("\u0001");
  return (
    <>
      {before}
      <Link to={`${LIST}/${owner.id}`}>{owner.name}</Link>
      {after}
    </>
  );
}

type Lists =
  | { status: "loading" }
  | { status: "ready"; vendors: VendorOption[]; categories: CategoryOption[] }
  | { status: "error" };

/** The vendors and categories the form offers; loaded once per mount. */
function useFormLists(api: ApiClient): Lists {
  const [lists, setLists] = useState<Lists>({ status: "loading" });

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

  return lists;
}

/** The form values of a stored article (the selling price is kept, never recalculated). */
function valuesOf(article: ArticleDetails): FormValues {
  const centsText = (price: number | string) => decimalText(Math.round(Number(price) * 100));
  return {
    vendorId: article.vendor.id,
    categoryId: article.category.id,
    name: article.name,
    manufacturerNumber: article.manufacturerNumber ?? "",
    buyingText: centsText(article.buyingPrice),
    sellingText: centsText(article.sellingPrice),
    sellingTouched: true,
    valuationText:
      article.valuation === null || article.valuation === undefined
        ? ""
        : centsText(article.valuation),
    eans: article.eans.map((ean) => ean.ean),
    generateCustomEan: false,
    mainEan: (article.eans.find((ean) => ean.isMain) ?? article.eans[0])?.ean ?? null,
  };
}

/** Create (`/neu`) and edit (`/:id/bearbeiten`) of an article. */
export function ArticleFormPage() {
  const { id } = useParams();
  return id ? <EditArticle id={id} /> : <CreateArticle />;
}

function CreateArticle() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const returnTo = returnPathOf(searchParams.get("returnTo"));
  const movementTitle = useMovementTitle(api, returnTo);
  // Presets from a delivery: the vendor is fixed, the EAN, the name or the manufacturer number is filled in (research R10).
  const presetVendorId = searchParams.get("vendorId") ?? "";
  const presetEan = searchParams.get("ean");
  const presetName = searchParams.get("name");
  const presetManufacturerNumber = searchParams.get("manufacturerNumber");
  const initial: FormValues = {
    ...EMPTY,
    vendorId: presetVendorId,
    name: presetName ?? "",
    manufacturerNumber: presetManufacturerNumber ?? "",
    eans: presetEan ? [normalise(presetEan)] : [],
    mainEan: presetEan ? normalise(presetEan) : null,
  };
  const lists = useFormLists(api);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);

  const create = async (input: ArticleInput): Promise<SubmitResult> => {
    try {
      const { data } = await api.send<ArticleDetails>("POST", "/api/articles", { body: input });
      if (returnTo !== null && data) {
        // Back to the delivery, which adds the article and focuses its count.
        void navigate(`${returnTo}?addArticle=${encodeURIComponent(data.id)}`);
        return { kind: "done" } as const;
      }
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
        <ViewState kind="error" alert text={t("error.network.body")} />
      ) : (
        <ArticleForm
          vendors={lists.status === "ready" ? lists.vendors : []}
          categories={lists.status === "ready" ? lists.categories : []}
          initial={initial}
          lockedVendorId={presetVendorId || undefined}
          returnTo={returnTo}
          movementTitle={movementTitle}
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

/** Edit (`/:id/bearbeiten`): the form filled with the article; saved with `If-Match`. */
function EditArticle({ id }: { id: string }) {
  const navigate = useNavigate();
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const load = useCallback((articleId: string) => readArticle(api, articleId), [api]);
  const { state, refresh, retry } = useDetails(load, id);
  const lists = useFormLists(api);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const detailsPath = `${LIST}/${encodeURIComponent(id)}`;
  const article = state.status === "ready" ? state.details.article : null;
  const name = article?.name ?? null;

  useEffect(() => {
    document.title = `${name === null ? t("articles.details.title") : t("articles.edit.title", { name })} – KILIAN`;
  }, [name]);

  // The article is gone: back to the list, which says so.
  useEffect(() => {
    if (state.status === "gone") {
      void navigate(LIST, {
        replace: true,
        state: { statusMessage: { tone: "error", text: t("articles.gone") } },
      });
    }
  }, [state.status, navigate]);

  const submit = async (input: ArticleInput): Promise<SubmitResult> => {
    if (state.status !== "ready") return { kind: "failed" };
    try {
      await api.send("PUT", `/api/articles/${encodeURIComponent(id)}`, {
        body: input,
        etag: state.details.etag,
      });
      void navigate(detailsPath, {
        state: {
          statusMessage: { tone: "success", text: t("articles.saved", { name: input.name ?? "" }) },
        },
      });
      return { kind: "done" };
    } catch (error) {
      if (error instanceof ValidationError) return { kind: "invalid", errors: error.errors };
      if (error instanceof ConflictError) return { kind: "conflict", error };
      if (error instanceof PreconditionFailedError) {
        // Another editor saved first: the current values are read and shown.
        setMessage({ tone: "warning", text: t("articles.conflict") });
        refresh();
        return { kind: "done" };
      }
      if (error instanceof NotFoundError) {
        void navigate(LIST, {
          state: { statusMessage: { tone: "error", text: t("articles.gone") } },
        });
        return { kind: "done" };
      }
      return { kind: "failed" };
    }
  };

  if (!article || lists.status === "loading") {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("articles.details.title")}
        goneText={t("articles.details.gone")}
        onRetry={retry}
      />
    );
  }

  // Keyed by the ETag of the loaded article: after a conflict the form starts again with the new values.
  return (
    <section className={styles.page}>
      <BackLink fallback={detailsPath} />
      <h1>{t("articles.edit.title", { name: article.name })}</h1>
      {lists.status === "error" ? (
        <ViewState kind="error" alert text={t("error.network.body")} />
      ) : (
        <ArticleForm
          key={state.status === "ready" ? state.details.etag : ""}
          vendors={lists.vendors}
          categories={lists.categories}
          initial={valuesOf(article)}
          lockedVendorId={undefined}
          returnTo={null}
          movementTitle={null}
          keepAfterSave={(saved) => saved}
          onSubmit={submit}
        />
      )}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}

type SubmitResult =
  | { kind: "saved" }
  | { kind: "done" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict"; error: ConflictError }
  | { kind: "failed" };

interface ArticleFormProps {
  vendors: VendorOption[];
  categories: CategoryOption[];
  initial: FormValues;
  /** Set from a delivery's `vendorId`: the vendor select is fixed to it. */
  lockedVendorId?: string;
  /** Set from a delivery's `returnTo`: cancel and the save go back there. */
  returnTo: string | null;
  /** The number of the delivery in `returnTo`, for the info line. */
  movementTitle: string | null;
  /** Create: the values the form starts over with after a save (vendor and category stay). */
  keepAfterSave: (saved: FormValues) => FormValues;
  onSubmit: (input: ArticleInput) => Promise<SubmitResult>;
}

function ArticleForm({
  vendors,
  categories,
  initial,
  lockedVendorId,
  returnTo,
  movementTitle,
  keepAfterSave,
  onSubmit,
}: ArticleFormProps) {
  const navigate = useNavigate();
  const location = useLocation();
  const [values, setValues] = useState<FormValues>(initial);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [eanError, setEanError] = useState<EanFieldError | null>(null);
  /** The article that holds the manufacturer number the server refused. */
  const [numberOwner, setNumberOwner] = useState<{ id: string; name: string } | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  const mounted = useRef(true);
  const nameRef = useRef<HTMLInputElement>(null);
  const manufacturerNumberRef = useRef<HTMLInputElement>(null);
  const buyingRef = useRef<HTMLInputElement>(null);
  const sellingRef = useRef<HTMLInputElement>(null);
  const valuationRef = useRef<HTMLInputElement>(null);
  const eansRef = useRef<HTMLInputElement>(null);
  const baseId = useId();
  const idOf = (suffix: string) => `${baseId}-${suffix}`;

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  // A deactivated vendor or category is offered only as the current value (marked as such).
  const selectableVendors = vendors.filter(
    (vendor) => vendor.isActive || vendor.id === initial.vendorId,
  );
  const selectableCategories = categories.filter(
    (category) => (category.isActive && category.isLeaf) || category.id === initial.categoryId,
  );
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
    // Wait for aria-invalid to render before moving focus. The searchable selects have no ref: they are found by id.
    const target: Record<FieldKey, () => HTMLElement | null> = {
      vendor: () => document.getElementById(idOf("vendor")),
      category: () => document.getElementById(idOf("category")),
      name: () => nameRef.current,
      manufacturerNumber: () => manufacturerNumberRef.current,
      buyingPrice: () => buyingRef.current,
      sellingPrice: () => sellingRef.current,
      valuation: () => valuationRef.current,
    };
    if (first) queueMicrotask(() => target[first]()?.focus());
  };

  const validate = (): { errors: FieldErrors; input?: ArticleInput } => {
    const found: FieldErrors = {};
    const name = values.name.trim();
    if (!values.vendorId) found.vendor = "articles.error.vendor.required";
    if (!values.categoryId) found.category = "articles.error.category.required";
    if (name === "") found.name = "articles.error.name.required";
    else if (name.length > MAX_NAME_LENGTH) found.name = "articles.error.name.tooLong";
    const manufacturerNumber = values.manufacturerNumber.trim();
    if (manufacturerNumber.length > MAX_MANUFACTURER_NUMBER_LENGTH) {
      found.manufacturerNumber = "articles.error.manufacturerNumber.tooLong";
    }
    if (hasVendor) {
      if ("error" in buying) found.buyingPrice = buying.error;
      if ("error" in selling) found.sellingPrice = selling.error;
    }
    const valuation = parseValuation(values.valuationText);
    if ("error" in valuation) found.valuation = valuation.error;
    if (
      Object.keys(found).length > 0 ||
      !("value" in buying) ||
      !("value" in selling) ||
      !("value" in valuation)
    ) {
      return { errors: found };
    }
    return {
      errors: found,
      input: {
        name,
        manufacturerNumber: manufacturerNumber === "" ? null : manufacturerNumber,
        vendorId: values.vendorId,
        categoryId: values.categoryId,
        buyingPrice: buying.value,
        sellingPrice: selling.value,
        valuation: valuation.value,
        eans: values.eans,
        generateCustomEan: values.generateCustomEan,
        mainEan:
          values.eans.length === 0
            ? null
            : values.mainEan !== null && values.eans.includes(values.mainEan)
              ? values.mainEan
              : values.eans[0]!,
      },
    };
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (savingRef.current) return;
    setFailed(false);
    setEanError(null);
    setNumberOwner(null);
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
    // The page took over (it navigates away or reads the article again).
    if (result.kind === "done") return;
    const serverErrors = result.kind === "invalid" ? mapServerErrors(result.errors) : null;
    const serverEan =
      result.kind === "invalid"
        ? mapEanErrors(result.errors)
        : result.kind === "conflict"
          ? mapEanConflict(result.error)
          : null;
    const serverNumberOwner =
      result.kind === "conflict" &&
      result.error.code === "manufacturerNumberAssigned" &&
      result.error.article
        ? { id: result.error.article.id, name: result.error.article.name }
        : null;
    if (serverNumberOwner) {
      setErrors({});
      setNumberOwner(serverNumberOwner);
      queueMicrotask(() => manufacturerNumberRef.current?.focus());
    } else if (serverErrors || serverEan) {
      setErrors(serverErrors ?? {});
      setEanError(serverEan);
      if (serverErrors) focusFirst(serverErrors);
      else queueMicrotask(() => eansRef.current?.focus());
    } else {
      setFailed(true);
    }
  };

  const cancel = () => {
    if (returnTo !== null) {
      void navigate(returnTo);
      return;
    }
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
      {returnTo !== null && movementTitle !== null && (
        <p className={styles.hint}>{t("articles.form.presetInfo", { title: movementTitle })}</p>
      )}
      <div className={styles.field}>
        <label id={idOf("vendor-label")} htmlFor={idOf("vendor")}>
          {t("articles.form.vendor")}
        </label>
        <SearchableSelect
          id={idOf("vendor")}
          label={t("articles.form.vendor")}
          labelledBy={idOf("vendor-label")}
          placeholder={t("articles.form.selectPlaceholder")}
          value={values.vendorId}
          disabled={lockedVendorId !== undefined}
          invalid={!!errors.vendor}
          describedBy={describedBy("vendor", lockedVendorId !== undefined && idOf("vendor-hint"))}
          options={selectableVendors.map((option) => ({
            value: option.id,
            label: option.name,
            isActive: option.isActive,
          }))}
          onChange={(vendorId) => update({ vendorId })}
        />
        {lockedVendorId !== undefined && (
          <p id={idOf("vendor-hint")} className={styles.hint}>
            {t("articles.form.presetVendor.hint")}
          </p>
        )}
        {error("vendor")}
      </div>
      <div className={styles.field}>
        <label id={idOf("category-label")} htmlFor={idOf("category")}>
          {t("articles.form.category")}
        </label>
        <SearchableSelect
          id={idOf("category")}
          label={t("articles.form.category")}
          labelledBy={idOf("category-label")}
          placeholder={t("articles.form.selectPlaceholder")}
          value={values.categoryId}
          invalid={!!errors.category}
          describedBy={describedBy("category")}
          options={[...selectableCategories]
            .sort((a, b) => a.displayName.localeCompare(b.displayName, "de"))
            .map((option) => ({
              value: option.id,
              label: option.displayName,
              isActive: option.isActive,
            }))}
          onChange={(categoryId) => update({ categoryId })}
        />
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
        <label htmlFor={idOf("manufacturerNumber")}>{t("articles.form.manufacturerNumber")}</label>
        <input
          ref={manufacturerNumberRef}
          id={idOf("manufacturerNumber")}
          type="text"
          autoComplete="off"
          value={values.manufacturerNumber}
          aria-invalid={errors.manufacturerNumber || numberOwner ? true : undefined}
          aria-describedby={describedBy(
            "manufacturerNumber",
            idOf("manufacturerNumber-hint"),
            numberOwner !== null && idOf("manufacturerNumber-assigned"),
          )}
          onChange={(event) => {
            setNumberOwner(null);
            update({ manufacturerNumber: event.target.value });
          }}
        />
        <p id={idOf("manufacturerNumber-hint")} className={styles.hint}>
          {t("articles.form.manufacturerNumber.hint")}
        </p>
        {error("manufacturerNumber")}
        {numberOwner && (
          <p id={idOf("manufacturerNumber-assigned")} className={styles.error}>
            <AssignedNumberText owner={numberOwner} />
          </p>
        )}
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
                tabIndex={0}
                className={styles.textButton}
                onClick={() => update({ sellingTouched: true, sellingText: suggestedText ?? "" })}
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
      <div className={styles.field}>
        <label htmlFor={idOf("valuation")}>{t("articles.form.valuation")}</label>
        <input
          ref={valuationRef}
          id={idOf("valuation")}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={values.valuationText}
          aria-invalid={errors.valuation ? true : undefined}
          aria-describedby={describedBy("valuation", idOf("valuation-hint"))}
          onChange={(event) => update({ valuationText: event.target.value })}
        />
        <p id={idOf("valuation-hint")} className={styles.hint}>
          {t("articles.form.valuation.hint")}
        </p>
        {error("valuation")}
      </div>
      <EanListField
        inputRef={eansRef}
        eans={values.eans}
        generateCustomEan={values.generateCustomEan}
        mainEan={values.mainEan}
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
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "articles.form.saving" : "articles.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={cancel}>
          {t("articles.form.cancel")}
        </button>
      </div>
    </form>
  );
}
