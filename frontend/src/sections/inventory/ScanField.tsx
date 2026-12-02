import { forwardRef, useId, type KeyboardEvent, type RefObject } from "react";
import {
  CameraScanButton,
  type CameraSessionHandle,
} from "../../components/camera/CameraScanButton";
import type { CameraCodeOutcome, CameraScanMode } from "../../components/camera/CameraScanDialog";
import { t } from "../../i18n/de";
import styles from "./InventoryCapturePage.module.css";

export interface ScanFieldProps {
  /** Enter: the text of the field, which is already cleared (the field never waits for the server). */
  onSubmit: (input: string) => void;
  /** The camera button right of the field; absent: no button. A camera code is delivered through `onCameraCode`. */
  camera?: {
    mode: CameraScanMode;
    onCode: (digits: string) => CameraCodeOutcome;
    onClose?: (reason?: "code" | "user") => void;
    sessionRef?: RefObject<CameraSessionHandle | null>;
    feedback?: boolean;
  };
}

/**
 * The scanner input of the capture page (research R10): a plain text input (manual mode also takes name text), focused
 * on load. Enter takes the value and clears the field at once; nothing here ever disables or blocks it.
 */
export const ScanField = forwardRef<HTMLInputElement, ScanFieldProps>(function ScanField(
  { onSubmit, camera },
  ref,
) {
  const hintId = useId();

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key !== "Enter") {
      return;
    }
    event.preventDefault();
    const input = event.currentTarget.value.trim();
    event.currentTarget.value = "";
    if (input !== "") {
      onSubmit(input);
    }
  };

  return (
    <div className={styles.scanField}>
      <label htmlFor={`${hintId}-input`}>{t("inventory.capture.field.label")}</label>
      <div className={styles.scanInputRow}>
        <input
          id={`${hintId}-input`}
          ref={ref}
          type="text"
          autoComplete="off"
          autoCapitalize="off"
          spellCheck={false}
          enterKeyHint="enter"
          aria-describedby={hintId}
          onKeyDown={onKeyDown}
        />
        {camera && <CameraScanButton {...camera} />}
      </div>
      <p id={hintId} className={styles.hint}>
        {t("inventory.capture.field.hint")}
      </p>
    </div>
  );
});
