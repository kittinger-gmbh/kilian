import { useId, type InputHTMLAttributes } from "react";
import { t } from "../i18n/de";
import { SearchableSelect, type SearchableSelectProps } from "./SearchableSelect";
import styles from "./FilterControls.module.css";

type FilterSelectProps = Omit<
  SearchableSelectProps,
  "label" | "labelledBy" | "id" | "className"
> & {
  /** The column (or field) name, for example "Lieferant". */
  text: string;
  /**
   * `false`: the control sits in the filter row of the table header, named "Filter {text}" (no visible
   * label, the column header is the label). `true` (phones, toolbars): a visible label above the control.
   */
  stacked: boolean;
};

/** A searchable drop-down filter: bare in the filter row, with a visible label when stacked. */
export function FilterSelect({ text, stacked, ...select }: FilterSelectProps) {
  const uid = useId();
  if (!stacked) {
    return <SearchableSelect {...select} label={t("filter.label", { name: text })} />;
  }
  return (
    <div className={styles.field}>
      <label id={`${uid}-label`} htmlFor={`${uid}-control`}>
        {text}
      </label>
      <SearchableSelect
        {...select}
        id={`${uid}-control`}
        label={text}
        labelledBy={`${uid}-label`}
      />
    </div>
  );
}

type FilterInputProps = Omit<InputHTMLAttributes<HTMLInputElement>, "id" | "className"> & {
  text: string;
  stacked: boolean;
};

/** A text filter with the same two looks as `FilterSelect`. */
export function FilterInput({ text, stacked, ...input }: FilterInputProps) {
  const uid = useId();
  if (!stacked) {
    return (
      <input
        {...input}
        type={input.type ?? "text"}
        className={styles.input}
        autoComplete="off"
        aria-label={t("filter.label", { name: text })}
      />
    );
  }
  return (
    <div className={styles.field}>
      <label htmlFor={`${uid}-control`}>{text}</label>
      <input
        {...input}
        id={`${uid}-control`}
        type={input.type ?? "text"}
        className={styles.input}
        autoComplete="off"
      />
    </div>
  );
}
