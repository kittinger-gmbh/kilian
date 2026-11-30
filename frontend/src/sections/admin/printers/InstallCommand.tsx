import { t } from "../../../i18n/de";
import buttonStyles from "../../../components/Button.module.css";
import styles from "./PrinterDetailsPage.module.css";

/**
 * The install command in a read-only monospace box with "Kopieren" (ui-routes.md "Admin details page", design guidelines
 * 3q). Copying confirms through `onCopied` (status bar) or reports `onCopyFailed`.
 */
export function InstallCommand({
  command,
  onCopied,
  onCopyFailed,
}: {
  command: string;
  onCopied: () => void;
  onCopyFailed: () => void;
}) {
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(command);
      onCopied();
    } catch {
      onCopyFailed();
    }
  };
  return (
    <div className={styles.command}>
      <code className={styles.code}>{command}</code>
      <button
        tabIndex={0}
        type="button"
        className={buttonStyles.secondary}
        onClick={() => void copy()}
      >
        {t("printers.setup.copy")}
      </button>
    </div>
  );
}
