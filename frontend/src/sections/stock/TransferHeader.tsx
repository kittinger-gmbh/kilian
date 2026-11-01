import { useId } from "react";
import { t } from "../../i18n/de";
import { problemMessage } from "./movementDocument";
import type { HeaderProps } from "./movementKinds";
import styles from "./MovementEditorPage.module.css";

/** Header of a transfer: the source ("Von") and the destination ("Nach"), both active, never the same. */
export function TransferHeader({ state, locations, disabled, problems, onChange }: HeaderProps) {
  const fromId = useId();
  const toId = useId();
  const fromErrorId = useId();
  const toErrorId = useId();
  const sourceProblem = problems.find((p) => p.code === "incomplete" && p.field === "source");
  const destinationProblem = problems.find(
    (p) => p.code === "incomplete" && p.field === "destination",
  );

  // Active ones, and a since-deactivated one that is still chosen.
  const options = (chosen: string) =>
    locations.filter((location) => location.isActive || location.id === chosen);

  return (
    <div className={styles.header}>
      <div className={styles.field}>
        <label htmlFor={fromId}>{t("stock.transfer.from")}</label>
        <select
          id={fromId}
          value={state.sourceLocationId}
          disabled={disabled}
          aria-invalid={sourceProblem ? true : undefined}
          aria-describedby={sourceProblem ? fromErrorId : undefined}
          onChange={(event) => onChange({ sourceLocationId: event.target.value })}
        >
          <option value="">{t("stock.header.pleaseChoose")}</option>
          {options(state.sourceLocationId).map((location) => (
            <option
              key={location.id}
              value={location.id}
              disabled={location.id === state.destinationLocationId}
            >
              {location.isActive
                ? location.name
                : t("stock.header.inactiveSuffix", { name: location.name })}
            </option>
          ))}
        </select>
        {sourceProblem && (
          <p id={fromErrorId} className={styles.error}>
            {t(problemMessage(sourceProblem))}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label htmlFor={toId}>{t("stock.transfer.to")}</label>
        <select
          id={toId}
          value={state.destinationLocationId}
          disabled={disabled}
          aria-invalid={destinationProblem ? true : undefined}
          aria-describedby={destinationProblem ? toErrorId : undefined}
          onChange={(event) => onChange({ destinationLocationId: event.target.value })}
        >
          <option value="">{t("stock.header.pleaseChoose")}</option>
          {options(state.destinationLocationId).map((location) => (
            <option
              key={location.id}
              value={location.id}
              disabled={location.id === state.sourceLocationId}
            >
              {location.isActive
                ? location.name
                : t("stock.header.inactiveSuffix", { name: location.name })}
            </option>
          ))}
        </select>
        {destinationProblem && (
          <p id={toErrorId} className={styles.error}>
            {t(problemMessage(destinationProblem))}
          </p>
        )}
      </div>
    </div>
  );
}
