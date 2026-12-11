import {
  useCallback,
  useEffect,
  useId,
  useMemo,
  useRef,
  useState,
  type FormEvent,
  type ReactNode,
} from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { BackLink } from "../../components/BackLink";
import { CameraScanButton } from "../../components/camera/CameraScanButton";
import { DetailsPlaceholder } from "../../components/DetailsParts";
import { SearchableSelect, type SelectOption } from "../../components/SearchableSelect";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { ViewState } from "../../components/ViewState";
import { useDetails } from "../../components/useDetails";
import { t, type MessageKey } from "../../i18n/de";
import formStyles from "../articles/ArticleFormPage.module.css";
import { cardNumberProblem, groupCardNumber } from "./cardNumber";
import { DuplicateDialog } from "./DuplicateDialog";
import styles from "./CustomerFormPage.module.css";
import {
  useCustomerApi,
  useDiscountLevelOptions,
  type CustomerSaveResult,
  type LevelsState,
} from "./useCustomers";
import type {
  CustomerDetails,
  CustomerWrite,
  DiscountLevelResponse,
  DuplicateResult,
} from "./types";

const LIST = "/kunden";
const NO_LEVEL = "none";

type FieldKey = "firstName" | "lastName" | "plz" | "email" | "phone" | "cardNumber";
/** The German text of each field's error (already translated). */
type FieldErrors = Partial<Record<FieldKey, string>>;

/** The values the User edits; the level is an id or `none`. */
interface FormValues {
  firstName: string;
  lastName: string;
  street: string;
  houseNumber: string;
  plz: string;
  place: string;
  email: string;
  phone: string;
  levelId: string;
  cardNumber: string;
}

/** The page order of the fields; the first one with an error gets the focus. */
const FIELD_ORDER = [
  "firstName",
  "lastName",
  "street",
  "houseNumber",
  "plz",
  "place",
  "email",
  "phone",
  "cardNumber",
] as const;

const PLZ = /^[1-9]\d{3}$/;
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const PHONE = /^[0-9+\-/() ]+$/;

/** The text of a value for the request: an empty field is `null`. */
const nullIfEmpty = (value: string): string | null => (value.trim() === "" ? null : value.trim());

function levelOptions(levels: readonly DiscountLevelResponse[]): SelectOption[] {
  return [
    { value: NO_LEVEL, label: t("customers.level.none") },
    ...levels.map((level) => ({
      value: level.id,
      label: t("customers.level.option", {
        name: level.name,
        percent: String(Number(level.percent)).replace(".", ","),
      }),
      isActive: true,
    })),
  ];
}

/** The values of a new customer: the default level is pre-selected. */
function emptyValues(levels: readonly DiscountLevelResponse[]): FormValues {
  return {
    firstName: "",
    lastName: "",
    street: "",
    houseNumber: "",
    plz: "",
    place: "",
    email: "",
    phone: "",
    levelId: levels.find((level) => level.isDefault)?.id ?? NO_LEVEL,
    cardNumber: "",
  };
}

/** The values of a stored customer (the card number is not edited). */
function valuesOf(customer: CustomerDetails): FormValues {
  return {
    firstName: customer.firstName ?? "",
    lastName: customer.lastName ?? "",
    street: customer.street ?? "",
    houseNumber: customer.houseNumber ?? "",
    plz: customer.plz ?? "",
    place: customer.place ?? "",
    email: customer.email ?? "",
    phone: customer.phone ?? "",
    levelId: customer.discountLevel?.id ?? NO_LEVEL,
    cardNumber: "",
  };
}

/** The server's field codes and the German texts they show at the field. */
function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const found: FieldErrors = {};
  const has = (name: string, code: string) => serverErrors[name]?.includes(code) === true;
  if (has("firstName", "required")) found.firstName = t("customers.error.firstName.required");
  if (has("lastName", "required")) found.lastName = t("customers.error.lastName.required");
  if (has("plz", "invalidFormat")) found.plz = t("customers.error.plz.format");
  if (has("email", "invalidFormat")) found.email = t("customers.error.email.format");
  if (has("phone", "invalidFormat")) found.phone = t("customers.error.phone.format");
  const card: Record<string, MessageKey> = {
    invalidCheckDigit: "customers.error.cardNumber.checkDigit",
    invalidFormat: "articles.ean.error.format",
    invalidLength: "articles.ean.error.length",
    outOfRange: "customers.error.cardNumber.range",
  };
  const code = Object.keys(card).find((candidate) => has("cardNumber", candidate));
  if (code) found.cardNumber = t(card[code]!);
  return Object.keys(found).length > 0 ? found : null;
}

/** The client checks of the form; the texts are those of ui-routes.md. */
function validate(values: FormValues, creating: boolean): FieldErrors {
  const found: FieldErrors = {};
  if (values.firstName.trim() === "") found.firstName = t("customers.error.firstName.required");
  if (values.lastName.trim() === "") found.lastName = t("customers.error.lastName.required");
  const plz = values.plz.trim();
  if (plz !== "" && !PLZ.test(plz)) found.plz = t("customers.error.plz.format");
  const email = values.email.trim();
  if (email !== "" && !EMAIL.test(email)) found.email = t("customers.error.email.format");
  const phone = values.phone.trim();
  if (phone !== "" && !PHONE.test(phone)) found.phone = t("customers.error.phone.format");
  const card = values.cardNumber.trim();
  if (creating && card !== "") {
    const problem = cardNumberProblem(card);
    const texts: Record<string, string> = {
      invalidFormat: t("articles.ean.error.format"),
      invalidLength: t("articles.ean.error.length"),
      invalidCheckDigit: t("customers.error.cardNumber.checkDigit"),
      outOfRange: t("customers.error.cardNumber.range"),
    };
    if (problem) found.cardNumber = texts[problem];
  }
  return found;
}

/**
 * The success text; a generated card number is named after it. The message travels in the router state, which must
 * stay cloneable (a React element there makes `history.pushState` throw): it is a plain string.
 */
function savedMessage(name: string, generatedNumber: string | null): StatusMessage {
  const saved = t("customers.saved", { name });
  if (generatedNumber === null) return { tone: "success", text: saved };
  const assigned = t("customers.cardNumber.assigned", { number: groupCardNumber(generatedNumber) });
  return { tone: "success", text: `${saved} ${assigned}` };
}

interface CustomerFormProps {
  mode: "create" | "edit";
  /** Edit: the customer's id (the duplicate check leaves it out). */
  customerId?: string;
  levels: readonly DiscountLevelResponse[];
  initial: FormValues;
  /** The save; the page reads the outcomes it has to show (conflict, inactive, gone). */
  save: (input: CustomerWrite) => Promise<CustomerSaveResult>;
  onSaved: (customer: CustomerDetails, generatedNumber: string | null) => void;
  onConflict: () => void;
  onInactive: () => void;
  onGone: () => void;
  onCancel: () => void;
}

/** The customer form: four groups, the duplicate check on Speichern, the field errors at their fields. */
function CustomerForm({
  mode,
  customerId,
  levels,
  initial,
  save,
  onSaved,
  onConflict,
  onInactive,
  onGone,
  onCancel,
}: CustomerFormProps) {
  const { duplicates } = useCustomerApi();
  const [values, setValues] = useState<FormValues>(initial);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [duplicateMatches, setDuplicateMatches] = useState<DuplicateResult | null>(null);
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);
  const busyRef = useRef(false);
  const baseId = useId();
  const idOf = (suffix: string) => `${baseId}-${suffix}`;
  const creating = mode === "create";
  const options = useMemo(() => levelOptions(levels), [levels]);

  const update = (patch: Partial<FormValues>) => setValues((current) => ({ ...current, ...patch }));

  const focusFirst = (found: FieldErrors) => {
    const first = FIELD_ORDER.find((field) => found[field as FieldKey]);
    if (first) queueMicrotask(() => document.getElementById(idOf(first))?.focus());
  };

  /** The request body: an absent level key on create means the default, so `none` is sent as `null`. */
  const buildInput = (): CustomerWrite => {
    const input: CustomerWrite = {
      firstName: nullIfEmpty(values.firstName),
      lastName: nullIfEmpty(values.lastName),
      street: nullIfEmpty(values.street),
      houseNumber: nullIfEmpty(values.houseNumber),
      plz: nullIfEmpty(values.plz),
      place: nullIfEmpty(values.place),
      email: nullIfEmpty(values.email),
      phone: nullIfEmpty(values.phone),
      discountLevelId: values.levelId === NO_LEVEL ? null : values.levelId,
    };
    if (creating && values.cardNumber.trim() !== "") input.cardNumber = values.cardNumber.trim();
    return input;
  };

  const persist = async () => {
    const input = buildInput();
    const result = await save(input);
    switch (result.kind) {
      case "saved":
        onSaved(result.customer, creating && !input.cardNumber ? result.customer.cardNumber : null);
        return;
      case "invalid": {
        const mapped = mapServerErrors(result.errors);
        if (mapped) {
          setErrors(mapped);
          focusFirst(mapped);
        } else {
          setFailed(true);
        }
        return;
      }
      case "cardNumberTaken":
        setErrors({ cardNumber: t("customers.error.cardNumber.taken") });
        queueMicrotask(() => document.getElementById(idOf("cardNumber"))?.focus());
        return;
      case "conflict":
        onConflict();
        return;
      case "inactive":
        onInactive();
        return;
      case "gone":
        onGone();
        return;
      default:
        setFailed(true);
    }
  };

  /** Runs `task` with the form busy; a second press while busy does nothing. */
  const whileBusy = async (task: () => Promise<void>) => {
    if (busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    try {
      await task();
    } catch {
      setFailed(true);
    } finally {
      busyRef.current = false;
      setBusy(false);
    }
  };

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setFailed(false);
    const found = validate(values, creating);
    setErrors(found);
    if (Object.keys(found).length > 0) {
      focusFirst(found);
      return;
    }
    void whileBusy(async () => {
      // The duplicate check first: matches open the dialog, which never blocks.
      const matches = await duplicates({
        id: customerId ?? null,
        firstName: nullIfEmpty(values.firstName),
        lastName: nullIfEmpty(values.lastName),
        street: nullIfEmpty(values.street),
        houseNumber: nullIfEmpty(values.houseNumber),
        plz: nullIfEmpty(values.plz),
        place: nullIfEmpty(values.place),
      });
      if (matches.byName.length > 0 || matches.byAddress.length > 0) {
        setDuplicateMatches(matches);
        return;
      }
      await persist();
    });
  };

  const confirmDuplicates = () => {
    setDuplicateMatches(null);
    void whileBusy(persist);
  };

  const describedBy = (field: FieldKey, ...extra: (string | false | undefined)[]) => {
    const ids = [...extra, errors[field] && idOf(`${field}-error`)].filter(Boolean);
    return ids.length > 0 ? ids.join(" ") : undefined;
  };

  /** One text field: label, input, optional camera button, hint and the error at the field. */
  const textField = (
    name: Exclude<FieldKey, "cardNumber"> | "street" | "houseNumber" | "place",
    label: string,
    options: { hint?: string; inputMode?: "numeric" | "tel" | "email" | "text" } = {},
  ): ReactNode => {
    const key = name as keyof FormValues;
    const field = name as FieldKey;
    return (
      <div className={formStyles.field}>
        <label htmlFor={idOf(name)}>{label}</label>
        <input
          id={idOf(name)}
          type="text"
          inputMode={options.inputMode}
          autoComplete="off"
          value={values[key]}
          aria-required={name === "firstName" || name === "lastName" ? true : undefined}
          aria-invalid={errors[field] ? true : undefined}
          aria-describedby={describedBy(field, options.hint !== undefined && idOf(`${name}-hint`))}
          onChange={(event) => update({ [key]: event.target.value } as Partial<FormValues>)}
        />
        {options.hint !== undefined && (
          <p id={idOf(`${name}-hint`)} className={formStyles.hint}>
            {options.hint}
          </p>
        )}
        {errors[field] && (
          <p id={idOf(`${field}-error`)} className={formStyles.error}>
            {errors[field]}
          </p>
        )}
      </div>
    );
  };

  return (
    <>
      <form noValidate className={`${formStyles.form} ${styles.form}`} onSubmit={submit}>
        <Group title={t("customers.group.person")} id={idOf("group-person")}>
          {textField("firstName", t("customers.form.firstName"))}
          {textField("lastName", t("customers.form.lastName"))}
        </Group>
        <Group title={t("customers.group.address")} id={idOf("group-address")}>
          {textField("street", t("customers.form.street"))}
          {textField("houseNumber", t("customers.form.houseNumber"), {
            hint: t("customers.form.houseNumber.hint"),
          })}
          {textField("plz", t("customers.form.plz"), { inputMode: "numeric" })}
          {textField("place", t("customers.form.place"))}
        </Group>
        <Group title={t("customers.group.contact")} id={idOf("group-contact")}>
          {textField("email", t("customers.form.email"), { inputMode: "email" })}
          {textField("phone", t("customers.form.phone"), { inputMode: "tel" })}
        </Group>
        <Group title={t("customers.group.card")} id={idOf("group-card")}>
          <div className={formStyles.field}>
            <label id={idOf("level-label")} htmlFor={idOf("level")}>
              {t("customers.form.level")}
            </label>
            <SearchableSelect
              id={idOf("level")}
              label={t("customers.form.level")}
              labelledBy={idOf("level-label")}
              placeholder={t("articles.form.selectPlaceholder")}
              value={values.levelId}
              options={options}
              onChange={(levelId) => update({ levelId })}
            />
          </div>
          {creating && (
            <div className={formStyles.field}>
              <label htmlFor={idOf("cardNumber")}>{t("customers.form.cardNumber")}</label>
              <input
                id={idOf("cardNumber")}
                type="text"
                inputMode="numeric"
                autoComplete="off"
                value={values.cardNumber}
                aria-invalid={errors.cardNumber ? true : undefined}
                aria-describedby={describedBy("cardNumber", idOf("cardNumber-hint"))}
                onChange={(event) => update({ cardNumber: event.target.value })}
              />
              <CameraScanButton
                mode="once"
                onCode={(digits) => {
                  // The same path as typing the digits.
                  update({ cardNumber: digits });
                  setErrors((current) => ({ ...current, cardNumber: undefined }));
                }}
                onClose={() => document.getElementById(idOf("cardNumber"))?.focus()}
              />
              <p id={idOf("cardNumber-hint")} className={formStyles.hint}>
                {t("customers.form.cardNumber.hint")}
              </p>
              {errors.cardNumber && (
                <p id={idOf("cardNumber-error")} className={formStyles.error}>
                  {errors.cardNumber}
                </p>
              )}
            </div>
          )}
        </Group>
        {failed && (
          <p role="alert" className={formStyles.error}>
            {t("common.saveFailed")}
          </p>
        )}
        <div className={formStyles.actions}>
          <button type="submit" tabIndex={0} className={formStyles.primary} disabled={busy}>
            {t(busy ? "customers.form.saving" : "customers.form.save")}
          </button>
          <button type="button" tabIndex={0} onClick={onCancel}>
            {t("customers.form.cancel")}
          </button>
        </div>
      </form>
      <DuplicateDialog
        open={duplicateMatches !== null}
        byName={duplicateMatches?.byName ?? []}
        byAddress={duplicateMatches?.byAddress ?? []}
        onConfirm={confirmDuplicates}
        onCancel={() => setDuplicateMatches(null)}
      />
    </>
  );
}

/** A labelled group of the form (guidelines 3e): a section with an `h2`. */
function Group({ title, id, children }: { title: string; id: string; children: ReactNode }) {
  const headingId = `${id}-heading`;
  return (
    <section id={id} className={styles.group} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.groupTitle}>
        {title}
      </h2>
      {children}
    </section>
  );
}

/** Create (`/kunden/neu`) and edit (`/kunden/:id/bearbeiten`). */
export function CustomerFormPage() {
  const { id } = useParams();
  return id ? <EditCustomer id={id} /> : <CreateCustomer />;
}

/** The form with its levels; the level list must be read first. */
function formWithLevels(
  levels: LevelsState,
  render: (levels: DiscountLevelResponse[]) => ReactNode,
): ReactNode {
  if (levels.status === "loading") return <ViewState kind="loading" />;
  if (levels.status === "error")
    return <ViewState kind="error" alert text={t("error.network.body")} />;
  return render(levels.levels);
}

/** Leaves the form: one step back when the page was reached inside the app, else the list. */
function useCancel(): () => void {
  const navigate = useNavigate();
  const location = useLocation();
  return useCallback(() => {
    if (location.key === "default") void navigate(LIST);
    else void navigate(-1);
  }, [location.key, navigate]);
}

function CreateCustomer() {
  const navigate = useNavigate();
  const cancel = useCancel();
  const { create } = useCustomerApi();
  const levels = useDiscountLevelOptions();
  const [message, setMessage] = useState<StatusMessage | null>(null);

  useEffect(() => {
    document.title = `${t("customers.new.title")} – KILIAN`;
  }, []);

  return (
    <section className={styles.page}>
      <h1>{t("customers.new.title")}</h1>
      {formWithLevels(levels, (list) => (
        <CustomerForm
          mode="create"
          levels={list}
          initial={emptyValues(list)}
          save={create}
          onSaved={(customer, generated) => {
            void navigate(`${LIST}/${encodeURIComponent(customer.id)}`, {
              state: { statusMessage: savedMessage(customer.displayName, generated) },
            });
          }}
          onConflict={() => setMessage({ tone: "warning", text: t("customers.conflict") })}
          onInactive={() => setMessage({ tone: "error", text: t("customers.inactive.note") })}
          onGone={() => setMessage({ tone: "error", text: t("customers.gone") })}
          onCancel={cancel}
        />
      ))}
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}

function EditCustomer({ id }: { id: string }) {
  const navigate = useNavigate();
  const cancel = useCancel();
  const { read, update } = useCustomerApi();
  const load = useCallback((customerId: string) => read(customerId), [read]);
  const { state, refresh, retry } = useDetails(load, id);
  const levels = useDiscountLevelOptions();
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const detailsPath = `${LIST}/${encodeURIComponent(id)}`;
  const customer = state.status === "ready" ? state.details.customer : null;
  const name = customer?.displayName ?? null;

  useEffect(() => {
    document.title = `${name === null ? t("customers.edit.loadingTitle") : t("customers.edit.title", { name })} – KILIAN`;
  }, [name]);

  if (!customer || levels.status === "loading") {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("customers.edit.loadingTitle")}
        goneText={t("customers.gone")}
        onRetry={retry}
      />
    );
  }

  return (
    <section className={styles.page}>
      <BackLink fallback={detailsPath} />
      <h1>{t("customers.edit.title", { name: customer.displayName })}</h1>
      {customer.status !== "active" ? (
        <>
          {customer.status === "deactivated" && (
            <p className={styles.note}>{t("customers.inactive.note")}</p>
          )}
          <p>
            <Link to={detailsPath} className={styles.link}>
              {t("customers.form.backToDetails")}
            </Link>
          </p>
        </>
      ) : (
        formWithLevels(levels, (list) => (
          // Keyed by the ETag: after a conflict the form starts again with the current values.
          <CustomerForm
            key={state.status === "ready" ? state.details.etag : ""}
            mode="edit"
            customerId={id}
            levels={list}
            initial={valuesOf(customer)}
            save={(input) => update(id, input, state.status === "ready" ? state.details.etag : "")}
            onSaved={(saved) => {
              void navigate(detailsPath, {
                state: { statusMessage: savedMessage(saved.displayName, null) },
              });
            }}
            onConflict={() => {
              // Another editor saved first: the current values are read and shown.
              setMessage({ tone: "warning", text: t("customers.conflict") });
              refresh();
            }}
            onInactive={() => refresh()}
            onGone={() => void navigate(LIST, { replace: true })}
            onCancel={cancel}
          />
        ))
      )}
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
