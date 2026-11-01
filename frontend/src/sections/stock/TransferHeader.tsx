import { useId } from "react";
import { t } from "../../i18n/de";
import { SearchableSelect } from "../../components/SearchableSelect";
import { problemMessage } from "./movementDocument";
import type { HeaderProps } from "./movementKinds";
import styles from "./MovementEditorPage.module.css";

/** Header of a transfer: the source ("Von") and the destination ("Nach"), both active, never the same. */
export function TransferHeader({
  state,
  locations,
  disabled,
  locked,
  problems,
  onChange,
}: HeaderProps) {
  const fromId = useId();
  const toId = useId();
  const fromLabelId = useId();
  const toLabelId = useId();
  const fromErrorId = useId();
  const toErrorId = useId();
  const fromHintId = useId();
  const toHintId = useId();
  const sourceProblem = problems.find((p) => p.code === "incomplete" && p.field === "source");
  const destinationProblem = problems.find(
    (p) => p.code === "incomplete" && p.field === "destination",
  );

  // Active ones, and a since-deactivated one that is still chosen. The other side's location is left out
  // (a transfer never has the same location twice).
  const options = (chosen: string, other: string) =>
    locations
      .filter((location) => location.isActive || location.id === chosen)
      .filter((location) => location.id !== other)
      .map((location) => ({
        value: location.id,
        label: location.name,
        isActive: location.isActive,
      }));

  return (
    <div className={styles.header}>
      <div className={styles.field}>
        <label id={fromLabelId} htmlFor={fromId}>
          {t("stock.transfer.from")}
        </label>
        <SearchableSelect
          id={fromId}
          label={t("stock.transfer.from")}
          labelledBy={fromLabelId}
          placeholder={t("stock.header.pleaseChoose")}
          value={state.sourceLocationId}
          disabled={disabled || locked}
          invalid={!!sourceProblem}
          describedBy={
            [locked && fromHintId, sourceProblem && fromErrorId].filter(Boolean).join(" ") ||
            undefined
          }
          options={options(state.sourceLocationId, state.destinationLocationId)}
          onChange={(sourceLocationId) => onChange({ sourceLocationId })}
        />
        {locked && (
          <p id={fromHintId} className={styles.hint}>
            {t("stock.header.locked")}
          </p>
        )}
        {sourceProblem && (
          <p id={fromErrorId} className={styles.error}>
            {t(problemMessage(sourceProblem))}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label id={toLabelId} htmlFor={toId}>
          {t("stock.transfer.to")}
        </label>
        <SearchableSelect
          id={toId}
          label={t("stock.transfer.to")}
          labelledBy={toLabelId}
          placeholder={t("stock.header.pleaseChoose")}
          value={state.destinationLocationId}
          disabled={disabled || locked}
          invalid={!!destinationProblem}
          describedBy={
            [locked && toHintId, destinationProblem && toErrorId].filter(Boolean).join(" ") ||
            undefined
          }
          options={options(state.destinationLocationId, state.sourceLocationId)}
          onChange={(destinationLocationId) => onChange({ destinationLocationId })}
        />
        {locked && (
          <p id={toHintId} className={styles.hint}>
            {t("stock.header.locked")}
          </p>
        )}
        {destinationProblem && (
          <p id={toErrorId} className={styles.error}>
            {t(problemMessage(destinationProblem))}
          </p>
        )}
      </div>
    </div>
  );
}
