import { useCallback, useEffect, useId, useMemo, useRef, useState, type FormEvent } from "react";
import { useLocation, useNavigate, useParams, useSearchParams } from "react-router";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
} from "../../api/client";
import { useAuth } from "../../auth/authContext";
import { BackLink } from "../../components/BackLink";
import { DetailsPlaceholder } from "../../components/DetailsParts";
import { SearchableSelect } from "../../components/SearchableSelect";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { useDetails } from "../../components/useDetails";
import { t } from "../../i18n/de";
import { AssignedNumberText } from "./AssignedNumberText";
import { SellingPriceField } from "./SellingPriceField";
import { EanListField, type EanFieldError } from "./EanListField";
import { normalise } from "../../lib/ean";
import { readArticle } from "./readArticle";
import { suggest } from "./priceSuggestion";
import type { ArticleDetails, ArticleInput } from "./types";
import {
  EMPTY,
  FIELD_ORDER,
  decimalText,
  mapEanConflict,
  mapEanErrors,
  mapServerErrors,
  parseOptionalPrice,
  parsePrice,
  returnPathOf,
  validateArticleForm,
  valuesOf,
  type CategoryOption,
  type FieldErrors,
  type FieldKey,
  type FormValues,
  type VendorOption,
} from "./articleFormModel";
import { useFormLists, useMovementTitle } from "./useArticleFormData";
import styles from "./ArticleFormPage.module.css";
import { ViewState } from "../../components/ViewState";

const LIST = "/artikel";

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
          // A delivery takes no commission goods, so an article created from one cannot be in such a category.
          side={returnTo !== null ? "normal" : "any"}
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
          side={article.isCommission ? "commission" : "normal"}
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
  /** Which categories are offered: an article never moves between normal and commission goods. */
  side: "any" | "normal" | "commission";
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
  side,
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
    (category) =>
      !category.isBuiltIn &&
      (side === "any" || Boolean(category.isCommission) === (side === "commission")) &&
      ((category.isActive && category.isLeaf) || category.id === initial.categoryId),
  );
  // Commission goods (feature 017): both prices are optional, nothing is filled in and there is no valuation.
  const commission = categories.find((c) => c.id === values.categoryId)?.isCommission ?? false;
  const vendor = vendors.find((v) => v.id === values.vendorId);
  const hasVendor = vendor !== undefined;

  const parse = commission ? parseOptionalPrice : parsePrice;
  const buying = parse(values.buyingText);
  const factorHundredths = vendor ? Math.round(Number(vendor.calculationFactor) * 100) : 0;
  const suggestion =
    hasVendor && "value" in buying && buying.value !== null
      ? suggest(Math.round(buying.value * 100), factorHundredths)
      : null;
  const suggestedText = typeof suggestion === "number" ? decimalText(suggestion) : null;
  const prefill = commission ? "" : (suggestedText ?? "");
  const sellingText = values.sellingTouched ? values.sellingText : prefill;
  const selling = parse(sellingText);
  const belowBuying =
    "value" in buying &&
    "value" in selling &&
    buying.value !== null &&
    selling.value !== null &&
    selling.value < buying.value;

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

  const validate = () => validateArticleForm(values, { hasVendor, buying, selling, commission });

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
    if (location.key === "default") void navigate("/artikel");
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
        <label htmlFor={idOf("buyingPrice")}>
          {t(commission ? "articles.form.buyingPrice.optional" : "articles.form.buyingPrice")}
        </label>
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
      <SellingPriceField
        idOf={idOf}
        optional={commission}
        inputRef={sellingRef}
        hasVendor={hasVendor}
        sellingText={sellingText}
        suggestion={suggestion}
        suggestedText={suggestedText}
        factorHundredths={factorHundredths}
        belowBuying={belowBuying}
        invalid={!!errors.sellingPrice}
        describedBy={describedBy}
        errorText={error("sellingPrice")}
        onChange={(text) => update({ sellingText: text, sellingTouched: true })}
      />
      {commission ? (
        error("valuation")
      ) : (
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
      )}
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
