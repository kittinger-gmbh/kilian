import { useState, type RefObject } from "react";
import { CameraScanButton } from "../../components/camera/CameraScanButton";
import { SearchIcon, TagIcon, UserSearchIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import styles from "./SalePage.module.css";

interface ScanRowProps {
  inputRef: RefObject<HTMLInputElement | null>;
  coarse: boolean;
  customerLinked: boolean;
  focusScan: () => void;
  /** A typed code was submitted (already trimmed, never empty). */
  onSubmit: (input: string) => void;
  /** The camera read a code. */
  onCode: (digits: string) => Promise<boolean | void>;
  onSearch: () => void;
  onCommission: () => void;
  onCustomerSearch: () => void;
}

/** The scan field with its camera, keyboard, article search, Kommissionsware and customer search tools. */
export function ScanRow({
  inputRef,
  coarse,
  customerLinked,
  focusScan,
  onSubmit,
  onCode,
  onSearch,
  onCommission,
  onCustomerSearch,
}: ScanRowProps) {
  const [keyboard, setKeyboard] = useState(false);
  const [text, setText] = useState("");

  const submitScan = () => {
    const input = text.trim();
    setText("");
    if (input !== "") {
      onSubmit(input);
    }
  };

  return (
    <div className={styles.scanRow}>
      <label className={styles.scanLabel} htmlFor="pos-scan">
        {t("pos.scan.label")}
      </label>
      <div className={styles.scanControls}>
        <input
          id="pos-scan"
          ref={inputRef}
          type="text"
          className={styles.scanInput}
          data-touch="primary"
          value={text}
          inputMode={coarse && !keyboard ? "none" : "text"}
          autoComplete="off"
          autoCapitalize="off"
          spellCheck={false}
          onChange={(event) => setText(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Enter") {
              event.preventDefault();
              submitScan();
            }
          }}
        />
        <CameraScanButton mode="once" onCode={onCode} onClose={focusScan} />
        {coarse && (
          <button
            type="button"
            tabIndex={0}
            className={styles.tool}
            aria-pressed={keyboard}
            onClick={() => {
              setKeyboard((value) => !value);
              focusScan();
            }}
          >
            {t("pos.scan.keyboard")}
          </button>
        )}
        <button type="button" tabIndex={0} className={styles.tool} onClick={onSearch}>
          <SearchIcon size={20} /> {t("pos.search.advanced")}
        </button>
        <button type="button" tabIndex={0} className={styles.tool} onClick={onCommission}>
          <TagIcon size={20} /> {t("pos.commission.title")}
        </button>
        {!customerLinked && (
          <button
            type="button"
            tabIndex={0}
            className={styles.tool}
            data-touch="primary"
            onClick={onCustomerSearch}
          >
            <UserSearchIcon size={20} /> {t("pos.customer.search")}
          </button>
        )}
      </div>
    </div>
  );
}
