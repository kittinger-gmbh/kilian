import { useId } from "react";
import { Link } from "react-router";
import { t } from "../../i18n/de";
import { SearchableSelect } from "../../components/SearchableSelect";
import { problemMessage } from "./movementDocument";
import type { HeaderProps } from "./movementKinds";
import type { MovementReason } from "./types";
import styles from "./MovementEditorPage.module.css";

/** The reason's name with the direction it allows ("Bruch (−)"; both directions add nothing) and the inactive suffix. */
function reasonLabel(reason: MovementReason): string {
  const name =
    reason.correctionDirection === "both"
      ? reason.name
      : t(`stock.correction.reasonOption.${reason.correctionDirection}`, { name: reason.name });
  return reason.isActive ? name : t("stock.header.inactiveSuffix", { name });
}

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
  locked,
  problems,
  onChange,
}: HeaderProps) {
  const reasonId = useId();
  const reasonLabelId = useId();
  const locationId = useId();
  const locationLabelId = useId();
  const reasonErrorId = useId();
  const reasonHintId = useId();
  const locationHintId = useId();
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
        <label id={reasonLabelId} htmlFor={reasonId}>
          {t("stock.correction.reason")}
        </label>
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
          <SearchableSelect
            id={reasonId}
            label={t("stock.correction.reason")}
            labelledBy={reasonLabelId}
            placeholder={t("stock.header.pleaseChoose")}
            value={state.reasonId}
            disabled={disabled || locked}
            invalid={!!reasonProblem}
            describedBy={
              [locked && reasonHintId, reasonProblem && reasonErrorId].filter(Boolean).join(" ") ||
              undefined
            }
            options={options.map((reason) => ({
              value: reason.id,
              // The label already carries "(deaktiviert)" for an inactive reason.
              label: reasonLabel(reason),
            }))}
            onChange={(reasonId) => onChange({ reasonId })}
          />
        )}
        {locked && !revert && (
          <p id={reasonHintId} className={styles.hint}>
            {t("stock.header.locked")}
          </p>
        )}
        {reasonProblem && (
          <p id={reasonErrorId} className={styles.error}>
            {t(problemMessage(reasonProblem))}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label id={locationLabelId} htmlFor={locationId}>
          {t("stock.correction.location")}
        </label>
        <SearchableSelect
          id={locationId}
          label={t("stock.correction.location")}
          labelledBy={locationLabelId}
          placeholder={t("stock.header.pleaseChoose")}
          value={state.correctionLocationId}
          disabled={disabled || locked}
          describedBy={locked ? locationHintId : undefined}
          options={locationOptions.map((location) => ({
            value: location.id,
            label: location.name,
            isActive: location.isActive,
          }))}
          onChange={(correctionLocationId) => onChange({ correctionLocationId })}
        />
        {locked && (
          <p id={locationHintId} className={styles.hint}>
            {t("stock.header.locked")}
          </p>
        )}
      </div>
    </div>
  );
}
