import { useId } from "react";
import { t } from "../../i18n/de";
import { SearchableSelect } from "../../components/SearchableSelect";
import type { HeaderProps } from "./movementKinds";
import { problemMessage } from "./movementDocument";
import styles from "./MovementEditorPage.module.css";

/** Header of a delivery: the vendor and the locations it is booked into (at least one). */
export function DeliveryHeader({
  state,
  vendors,
  locations,
  disabled,
  locked,
  problems,
  onChange,
  onToggleLocation,
}: HeaderProps) {
  const vendorId = useId();
  const vendorLabelId = useId();
  const vendorErrorId = useId();
  const vendorHintId = useId();
  const locationsErrorId = useId();
  const vendorProblem = problems.find((p) => p.code === "incomplete" && p.field === "vendor");
  const locationsProblem = problems.find((p) => p.code === "incomplete" && p.field === "locations");

  // Active ones, and a since-deactivated one that is still chosen.
  const vendorOptions = vendors.filter((v) => v.isActive || v.id === state.vendorId);
  const locationOptions = locations.filter((l) => l.isActive || state.locationIds.includes(l.id));

  return (
    <div className={styles.header}>
      <div className={styles.field}>
        <label id={vendorLabelId} htmlFor={vendorId}>
          {t("stock.header.vendor")}
        </label>
        <SearchableSelect
          id={vendorId}
          label={t("stock.header.vendor")}
          labelledBy={vendorLabelId}
          placeholder={t("stock.header.pleaseChoose")}
          value={state.vendorId}
          disabled={disabled || locked}
          invalid={!!vendorProblem}
          describedBy={
            [locked && vendorHintId, vendorProblem && vendorErrorId].filter(Boolean).join(" ") ||
            undefined
          }
          options={vendorOptions.map((vendor) => ({
            value: vendor.id,
            label: vendor.name,
            isActive: vendor.isActive,
          }))}
          onChange={(vendorId) => onChange({ vendorId })}
        />
        {locked && (
          <p id={vendorHintId} className={styles.hint}>
            {t("stock.header.vendorLocked")}
          </p>
        )}
        {vendorProblem && (
          <p id={vendorErrorId} className={styles.error}>
            {t(problemMessage(vendorProblem))}
          </p>
        )}
      </div>
      <fieldset className={styles.fieldset} disabled={disabled}>
        <legend>{t("stock.header.locations")}</legend>
        <div className={styles.checks}>
          {locationOptions.map((location, index) => (
            <label key={location.id} className={styles.check}>
              <input
                type="checkbox"
                checked={state.locationIds.includes(location.id)}
                aria-invalid={locationsProblem && index === 0 ? true : undefined}
                aria-describedby={locationsProblem ? locationsErrorId : undefined}
                onChange={(event) => onToggleLocation(location.id, event.target.checked)}
              />
              {location.isActive
                ? location.name
                : t("stock.header.inactiveSuffix", { name: location.name })}
            </label>
          ))}
        </div>
        {locationsProblem && (
          <p id={locationsErrorId} className={styles.error}>
            {t(problemMessage(locationsProblem))}
          </p>
        )}
      </fieldset>
    </div>
  );
}
