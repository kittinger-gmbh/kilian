import { useId } from "react";
import { t } from "../../i18n/de";
import type { HeaderProps } from "./movementKinds";
import { problemMessage } from "./movementDocument";
import styles from "./MovementEditorPage.module.css";

/** Header of a delivery: the vendor and the locations it is booked into (at least one). */
export function DeliveryHeader({
  state,
  vendors,
  locations,
  disabled,
  problems,
  onChange,
  onToggleLocation,
}: HeaderProps) {
  const vendorId = useId();
  const vendorErrorId = useId();
  const locationsErrorId = useId();
  const vendorProblem = problems.find((p) => p.code === "incomplete" && p.field === "vendor");
  const locationsProblem = problems.find((p) => p.code === "incomplete" && p.field === "locations");

  // Active ones, and a since-deactivated one that is still chosen.
  const vendorOptions = vendors.filter((v) => v.isActive || v.id === state.vendorId);
  const locationOptions = locations.filter((l) => l.isActive || state.locationIds.includes(l.id));

  return (
    <div className={styles.header}>
      <div className={styles.field}>
        <label htmlFor={vendorId}>{t("stock.header.vendor")}</label>
        <select
          id={vendorId}
          value={state.vendorId}
          disabled={disabled}
          aria-invalid={vendorProblem ? true : undefined}
          aria-describedby={vendorProblem ? vendorErrorId : undefined}
          onChange={(event) => onChange({ vendorId: event.target.value })}
        >
          <option value="">{t("stock.header.pleaseChoose")}</option>
          {vendorOptions.map((vendor) => (
            <option key={vendor.id} value={vendor.id}>
              {vendor.isActive
                ? vendor.name
                : t("stock.header.inactiveSuffix", { name: vendor.name })}
            </option>
          ))}
        </select>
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
