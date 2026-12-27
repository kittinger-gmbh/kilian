import {
  useEffect,
  useId,
  useMemo,
  useRef,
  useState,
  type ChangeEvent,
  type FormEvent,
} from "react";
import { AlertTriangleIcon } from "../../../components/Icons";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { ViewState } from "../../../components/ViewState";
import { t, type MessageKey } from "../../../i18n/de";
import { LogoDialog, type LogoResult } from "./LogoDialog";
import { ReceiptPreview } from "./ReceiptPreview";
import styles from "./CompanyProfilePage.module.css";
import buttons from "../../../components/Button.module.css";
import { useCompanyProfile, type CompanyProfileInput } from "./useCompanyProfile";

/** Country of a company that has none yet (the default of the form). */
const DEFAULT_COUNTRY = "Österreich";
const MAX_SHORT = 100;
const MAX_NAME_LINES = 2;
const MAX_TEXT = 200;
const MAX_VAT = 20;
const MAX_PHONE = 100;
const MAX_WEBSITE = 100;
/** Austrian UID number as the hint shows it: "ATU" and eight digits. */
const VAT_ID = /^ATU\d{8}$/;
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

interface FormValues {
  name: string;
  street: string;
  postalCode: string;
  town: string;
  country: string;
  vatId: string;
  phone: string;
  email: string;
  website: string;
  headerText: string;
  footerText: string;
}

type FieldName = keyof FormValues;

/** The logo of the next save: the converted file, `"removed"` (sent as `null`) or unchanged (`null`, omitted). */
type LogoChange = LogoResult | "removed" | null;

interface FieldError {
  key: MessageKey;
  params?: Record<string, number>;
}

const EMPTY: FormValues = {
  name: "",
  street: "",
  postalCode: "",
  town: "",
  country: DEFAULT_COUNTRY,
  vatId: "",
  phone: "",
  email: "",
  website: "",
  headerText: "",
  footerText: "",
};

const REQUIRED: Partial<Record<FieldName, MessageKey>> = {
  name: "company.error.name.required",
  street: "company.error.street.required",
  postalCode: "company.error.postalCode.required",
  town: "company.error.town.required",
  country: "company.error.country.required",
};

const FIELD_ORDER: FieldName[] = [
  "name",
  "street",
  "postalCode",
  "town",
  "country",
  "vatId",
  "phone",
  "email",
  "website",
  "headerText",
  "footerText",
];

function fromProfile(profile: CompanyProfileInput | null): FormValues {
  if (!profile) return EMPTY;
  return {
    name: profile.name,
    street: profile.street,
    postalCode: profile.postalCode,
    town: profile.town,
    country: profile.country || DEFAULT_COUNTRY,
    vatId: profile.vatId ?? "",
    phone: profile.phone ?? "",
    email: profile.email ?? "",
    website: profile.website ?? "",
    headerText: profile.headerText ?? "",
    footerText: profile.footerText ?? "",
  };
}

function validate(values: FormValues): Partial<Record<FieldName, FieldError>> {
  const found: Partial<Record<FieldName, FieldError>> = {};
  for (const field of FIELD_ORDER) {
    const value = values[field].trim();
    const required = REQUIRED[field];
    if (required && value === "") {
      found[field] = { key: required };
    }
  }
  const limits: Partial<Record<FieldName, number>> = {
    name: MAX_SHORT,
    street: MAX_SHORT,
    town: MAX_SHORT,
    country: 60,
    vatId: MAX_VAT,
    phone: MAX_PHONE,
    website: MAX_WEBSITE,
    email: 100,
    headerText: MAX_TEXT,
    footerText: MAX_TEXT,
  };
  for (const [field, max] of Object.entries(limits) as [FieldName, number][]) {
    if (!found[field] && values[field].trim().length > max) {
      found[field] = { key: "company.error.tooLong", params: { max } };
    }
  }
  if (!found.name && values.name.trim().split("\n").length > MAX_NAME_LINES) {
    found.name = { key: "company.error.tooManyLines", params: { max: MAX_NAME_LINES } };
  }
  if (
    !found.postalCode &&
    values.postalCode.trim().length > 0 &&
    values.postalCode.trim().length < 3
  ) {
    found.postalCode = { key: "company.error.postalCode.invalid" };
  }
  const vatId = normalizeVatId(values.vatId);
  if (!found.vatId && vatId !== null && !VAT_ID.test(vatId)) {
    found.vatId = { key: "company.error.vatId" };
  }
  const email = values.email.trim();
  if (!found.email && email !== "" && !EMAIL.test(email)) {
    found.email = { key: "company.error.email" };
  }
  return found;
}

/** Upper case without blanks; `null` when empty (the UID number is optional). */
function normalizeVatId(value: string): string | null {
  const compact = value.replace(/\s/g, "").toUpperCase();
  return compact === "" ? null : compact;
}

function toBase64(bytes: Uint8Array): string {
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return btoa(binary);
}

function toInput(values: FormValues, logo: LogoChange): CompanyProfileInput {
  const optional = (value: string) => (value.trim() === "" ? null : value.trim());
  const input: CompanyProfileInput = {
    name: values.name.trim(),
    street: values.street.trim(),
    postalCode: values.postalCode.trim(),
    town: values.town.trim(),
    country: values.country.trim(),
    vatId: normalizeVatId(values.vatId),
    phone: optional(values.phone),
    email: optional(values.email),
    website: optional(values.website),
    headerText: optional(values.headerText),
    footerText: optional(values.footerText),
  };
  if (logo === "removed") input.logo = null;
  else if (logo) input.logo = toBase64(logo.pbm);
  return input;
}

/** Admin › Firmendaten (feature 012, US4): the company data for receipts, with the live receipt preview. */
export default function CompanyProfilePage() {
  const { profile, etag, failed, version, save, reload, previewPng } = useCompanyProfile();
  const [values, setValues] = useState<FormValues>(EMPTY);
  const [logo, setLogo] = useState<LogoChange>(null);
  const [logoOpen, setLogoOpen] = useState(false);
  const [errors, setErrors] = useState<Partial<Record<FieldName, FieldError>>>({});
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  const inputs = useRef<Partial<Record<FieldName, HTMLInputElement | HTMLTextAreaElement | null>>>(
    {},
  );
  const baseId = useId();
  const titleId = `${baseId}-title`;

  // Reads start the form again with the data that were read; saves keep what was typed.
  const [seenVersion, setSeenVersion] = useState(version);
  if (version !== seenVersion) {
    setSeenVersion(version);
    setValues(fromProfile(profile));
    setLogo(null);
    setErrors({});
  }

  useEffect(() => {
    document.title = t("company.pageTitle");
  }, []);

  const input = useMemo(() => toInput(values, logo), [values, logo]);
  const hasLogo = logo === null ? (profile?.logoWidth ?? null) !== null : logo !== "removed";
  const complete = profile?.complete === true;

  const dismissMessage = () => setMessage(null);
  const update = (field: FieldName, value: string) => {
    setValues((current) => ({ ...current, [field]: value }));
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (savingRef.current) return;
    setMessage(null);
    const found = validate(values);
    setErrors(found);
    const first = FIELD_ORDER.find((field) => found[field]);
    if (first) {
      queueMicrotask(() => inputs.current[first]?.focus());
      return;
    }
    savingRef.current = true;
    setSaving(true);
    try {
      const outcome = await save(toInput(values, logo), { firstSave: etag === null });
      if (outcome === "conflict") {
        setMessage({ tone: "warning", text: t("company.conflict") });
        await reload();
      } else {
        setLogo(null);
        setMessage({ tone: "success", text: t("company.saved") });
      }
    } catch {
      setMessage({ tone: "error", text: t("company.saveFailed") });
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  const idOf = (field: FieldName) => `${baseId}-${field}`;
  /** The hint or counter of the field, then its error (when there is one). */
  const describedBy = (field: FieldName, ...extra: (string | false)[]) => {
    const ids = [...extra, errors[field] && `${idOf(field)}-error`].filter(Boolean);
    return ids.length > 0 ? ids.join(" ") : undefined;
  };

  const renderField = (
    field: FieldName,
    label: string,
    options: { hint?: string; multiline?: boolean; rows?: number; counter?: boolean } = {},
  ) => {
    const error = errors[field];
    const required = REQUIRED[field] !== undefined;
    const common = {
      id: idOf(field),
      name: field,
      value: values[field],
      "aria-required": required || undefined,
      "aria-invalid": error ? true : undefined,
      "aria-describedby": describedBy(
        field,
        options.hint !== undefined && `${idOf(field)}-hint`,
        options.counter === true && `${idOf(field)}-counter`,
      ),
      onChange: (event: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) =>
        update(field, event.target.value),
    };
    return (
      <div className={styles.field}>
        <label htmlFor={idOf(field)}>{label}</label>
        {options.hint && (
          <p id={`${idOf(field)}-hint`} className={styles.hint}>
            {options.hint}
          </p>
        )}
        {options.multiline ? (
          <textarea
            {...common}
            rows={options.rows ?? 3}
            ref={(element) => {
              inputs.current[field] = element;
            }}
          />
        ) : (
          <input
            {...common}
            type="text"
            ref={(element) => {
              inputs.current[field] = element;
            }}
          />
        )}
        {options.counter && (
          <p id={`${idOf(field)}-counter`} className={styles.hint}>
            {t("company.field.textCounter", { count: values[field].length })}
          </p>
        )}
        {error && (
          <p id={`${idOf(field)}-error`} className={styles.error}>
            {t(error.key, error.params)}
          </p>
        )}
      </div>
    );
  };

  // The page is a named region: its content sits in a landmark even outside the shell's main.
  const header = <h1 id={titleId}>{t("company.title")}</h1>;

  if (failed && version > 0) {
    return (
      <section className={styles.page} aria-labelledby={titleId}>
        {header}
        <ViewState kind="error" alert text={t("error.network.body")} />
      </section>
    );
  }
  if (version === 0) {
    return (
      <section className={styles.page} aria-labelledby={titleId}>
        {header}
        <ViewState kind="loading" />
      </section>
    );
  }

  return (
    <section className={styles.page} aria-labelledby={titleId}>
      {header}
      {!complete && (
        <p className={styles.banner}>
          <AlertTriangleIcon />
          <span>{t("company.incompleteBanner")}</span>
        </p>
      )}
      <div className={styles.layout}>
        <form noValidate className={styles.form} onSubmit={(event) => void submit(event)}>
          {renderField("name", t("company.field.name"), {
            hint: t("company.field.nameHint"),
            multiline: true,
            rows: MAX_NAME_LINES,
          })}
          {renderField("street", t("company.field.street"))}
          {renderField("postalCode", t("company.field.postalCode"))}
          {renderField("town", t("company.field.city"))}
          {renderField("country", t("company.field.country"))}
          {renderField("vatId", t("company.field.vatId"), { hint: t("company.field.vatIdHint") })}
          {renderField("phone", t("company.field.phone"))}
          {renderField("email", t("company.field.email"))}
          {renderField("website", t("company.field.website"))}
          {renderField("headerText", t("company.field.header"), { multiline: true, counter: true })}
          {renderField("footerText", t("company.field.footer"), { multiline: true, counter: true })}

          <div className={styles.logo}>
            <h2 className={styles.sectionTitle}>{t("company.logo.title")}</h2>
            {hasLogo && <p className={styles.hint}>{t("company.logo.present")}</p>}
            <div className={styles.logoActions}>
              <button
                type="button"
                tabIndex={0}
                className={`${buttons.button} ${buttons.secondary}`}
                onClick={() => setLogoOpen(true)}
              >
                {t("company.logo.upload")}
              </button>
              {hasLogo && (
                <button
                  type="button"
                  tabIndex={0}
                  className={`${buttons.button} ${buttons.quiet}`}
                  onClick={() => setLogo("removed")}
                >
                  {t("company.logo.remove")}
                </button>
              )}
            </div>
          </div>

          <div className={styles.actions}>
            <button
              type="submit"
              tabIndex={0}
              className={`${buttons.button} ${buttons.primary}`}
              disabled={saving}
            >
              {t("company.save")}
            </button>
          </div>
        </form>

        <ReceiptPreview input={input} previewPng={previewPng} />
      </div>

      <LogoDialog
        open={logoOpen}
        onClose={() => setLogoOpen(false)}
        onApply={(result) => {
          setLogo(result);
          setLogoOpen(false);
        }}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
