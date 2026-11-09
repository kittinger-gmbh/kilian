import { useId, type InputHTMLAttributes, type ReactNode } from "react";
import { t } from "../i18n/de";
import { SearchableSelect, type SearchableSelectProps } from "./SearchableSelect";
import { SortButton } from "./SortButton";
import type { SortDirection } from "./sortState";
import styles from "./FilterControls.module.css";

/** The sort button beside a filter control: column name, state and the activation handler. */
export interface FilterSort {
  column: string;
  state: "off" | SortDirection;
  onChange: () => void;
}

/** The control and, when the column is sortable, its sort button on the same line. */
export function WithSort({
  sort,
  stacked,
  children,
}: {
  sort?: FilterSort;
  stacked: boolean;
  children: ReactNode;
}) {
  if (!sort) {
    return children;
  }
  return (
    <div className={styles.row}>
      {children}
      <SortButton {...sort} compact={!stacked} />
    </div>
  );
}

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
  /** The column is sortable: its sort button sits beside the control. */
  sort?: FilterSort;
};

/** A searchable drop-down filter: bare in the filter row, with a visible label when stacked. */
export function FilterSelect({ text, stacked, sort, ...select }: FilterSelectProps) {
  const uid = useId();
  if (!stacked) {
    return (
      <WithSort sort={sort} stacked={stacked}>
        <SearchableSelect
          {...select}
          className={styles.compactSelect}
          label={t("filter.label", { name: text })}
        />
      </WithSort>
    );
  }
  return (
    <div className={styles.field}>
      <label id={`${uid}-label`} htmlFor={`${uid}-control`}>
        {text}
      </label>
      <WithSort sort={sort} stacked={stacked}>
        <SearchableSelect
          {...select}
          id={`${uid}-control`}
          label={text}
          labelledBy={`${uid}-label`}
        />
      </WithSort>
    </div>
  );
}

type FilterInputProps = Omit<InputHTMLAttributes<HTMLInputElement>, "id" | "className"> & {
  text: string;
  stacked: boolean;
  sort?: FilterSort;
};

/** A text filter with the same two looks as `FilterSelect`. */
export function FilterInput({ text, stacked, sort, ...input }: FilterInputProps) {
  const uid = useId();
  if (!stacked) {
    return (
      <WithSort sort={sort} stacked={stacked}>
        <input
          {...input}
          type={input.type ?? "text"}
          className={`${styles.input} ${styles.compactInput}`}
          autoComplete="off"
          aria-label={t("filter.label", { name: text })}
        />
      </WithSort>
    );
  }
  return (
    <div className={styles.field}>
      <label htmlFor={`${uid}-control`}>{text}</label>
      <WithSort sort={sort} stacked={stacked}>
        <input
          {...input}
          id={`${uid}-control`}
          type={input.type ?? "text"}
          className={styles.input}
          autoComplete="off"
        />
      </WithSort>
    </div>
  );
}
