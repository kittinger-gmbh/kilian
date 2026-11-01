import { useId } from "react";
import { Link } from "react-router";
import { t } from "../../i18n/de";
import { problemMessage } from "./movementDocument";
import type { HeaderProps } from "./movementKinds";
import styles from "./MovementEditorPage.module.css";

/**
 * Header of a correction: the reason (the active Admin-created ones; the fixed reasons are not offered) and the location the
 * next line is added to.
 */
export function CorrectionHeader({
  state,
  locations,
  reasons,
  canManageReasons,
  revert = false,
  disabled,
  problems,
  onChange,
}: HeaderProps) {
  const reasonId = useId();
  const locationId = useId();
  const reasonErrorId = useId();
  const reasonProblem = problems.find(
    (p) => (p.code === "incomplete" && p.field === "reason") || p.code === "reasonNotAllowed",
  );

  // Admin-created reasons that are active, and a since-deactivated one that is still chosen.
  const adminReasons = reasons.filter((reason) => reason.fixedKind == null);
  const available = adminReasons.filter((reason) => reason.isActive);
  const options = adminReasons.filter((reason) => reason.isActive || reason.id === state.reasonId);
  const locationOptions = locations.filter(
    (location) => location.isActive || location.id === state.correctionLocationId,
  );

  return (
    <div className={styles.header}>
      <div className={styles.field}>
        <label htmlFor={reasonId}>{t("stock.correction.reason")}</label>
        {revert ? (
          <p className={styles.fixedReason}>{t("stock.revert.reason")}</p>
        ) : available.length === 0 && state.reasonId === "" ? (
          <p>
            {t("stock.correction.noReason")}
            {canManageReasons && (
              <>
                {" "}
                <Link to="/admin/bewegungsgruende">{t("stock.correction.noReason.link")}</Link>
              </>
            )}
          </p>
        ) : (
          <select
            id={reasonId}
            value={state.reasonId}
            disabled={disabled}
            aria-invalid={reasonProblem ? true : undefined}
            aria-describedby={reasonProblem ? reasonErrorId : undefined}
            onChange={(event) => onChange({ reasonId: event.target.value })}
          >
            <option value="">{t("stock.header.pleaseChoose")}</option>
            {options.map((reason) => (
              <option key={reason.id} value={reason.id}>
                {reason.isActive
                  ? reason.name
                  : t("stock.header.inactiveSuffix", { name: reason.name })}
              </option>
            ))}
          </select>
        )}
        {reasonProblem && (
          <p id={reasonErrorId} className={styles.error}>
            {t(problemMessage(reasonProblem))}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label htmlFor={locationId}>{t("stock.correction.location")}</label>
        <select
          id={locationId}
          value={state.correctionLocationId}
          disabled={disabled}
          onChange={(event) => onChange({ correctionLocationId: event.target.value })}
        >
          <option value="">{t("stock.header.pleaseChoose")}</option>
          {locationOptions.map((location) => (
            <option key={location.id} value={location.id}>
              {location.isActive
                ? location.name
                : t("stock.header.inactiveSuffix", { name: location.name })}
            </option>
          ))}
        </select>
      </div>
    </div>
  );
}
