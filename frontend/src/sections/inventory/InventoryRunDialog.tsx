import {
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type FormEvent,
  type KeyboardEvent,
} from "react";
import { SearchableSelect, type SelectOption } from "../../components/SearchableSelect";
import styles from "../../components/FormDialog.module.css";
import { t } from "../../i18n/de";
import { formatCalendarDate } from "./inventoryTexts";
import { refusalText, todayIso, type RunInput, type RunWriteResult } from "./runApi";
import type { InventoryRunDetails } from "./types";
import type { LocationOption } from "./useInventoryRuns";
import { ViewState } from "../../components/ViewState";

export interface InventoryRunDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Edit mode: the run to change. */
  runId?: string;
  /** Edit mode: reads the run (with its ETag and `hasEntries`). */
  loadRun?: (id: string) => Promise<InventoryRunDetails>;
  /** The locations to choose from; deactivated ones are offered only for the run's current location. */
  locations: readonly LocationOption[];
  /** Cancel, Esc, or after a save. */
  onClose: () => void;
  /** Resolves with the outcome; `etag` (the run's ETag) is passed in edit mode. */
  onSubmit: (input: RunInput, etag?: string) => Promise<RunWriteResult>;
  /** Add mode: the runs not booked yet. Choosing a location that has one shows it at the location field; nothing is sent. */
  unbookedRuns?: readonly UnbookedRun[];
}

/** A run that is not booked yet (open or closed); a second run for its location is refused. */
export interface UnbookedRun {
  locationId: string;
  locationName: string;
  inventoryDate: string;
}

type FieldKey = "location" | "date";
type FieldErrors = Partial<Record<FieldKey, string>>;

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

/**
 * The run dialog of the list ("Neue Inventur") and of the run header ("Inventur bearbeiten"): location and Stichtag.
 * With entries both are read-only (`hasEntries`); a save refused by the server shows its German message in the dialog.
 */
export function InventoryRunDialog({
  open,
  mode,
  runId,
  loadRun,
  locations,
  onClose,
  onSubmit,
  unbookedRuns,
}: InventoryRunDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  // A layout effect, so the dialog is open before the form (a child) focuses its first field in its
  // own effect: a closed <dialog> cannot take focus.
  useLayoutEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    // A search popup of a SearchableSelect handles its own Escape (it stops the event).
    if (event.key === "Escape" && !event.defaultPrevented) {
      event.preventDefault();
      onClose();
      return;
    }
    if (event.key !== "Tab") {
      return;
    }
    const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) {
      return;
    }
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  const title = t(mode === "add" ? "inventory.dialog.addTitle" : "inventory.dialog.editTitle");

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) {
          onClose();
        }
      }}
    >
      {open && (
        <>
          <h2 id={titleId} className={styles.title}>
            {title}
          </h2>
          {mode === "edit" && runId !== undefined && loadRun ? (
            <EditRun
              key={runId}
              runId={runId}
              loadRun={loadRun}
              locations={locations}
              onClose={onClose}
              onSubmit={onSubmit}
            />
          ) : (
            <RunForm
              mode="add"
              locations={locations}
              initial={{ locationId: "", inventoryDate: todayIso() }}
              locked={false}
              unbookedRuns={unbookedRuns}
              onClose={onClose}
              onSubmit={onSubmit}
            />
          )}
        </>
      )}
    </dialog>
  );
}

interface EditRunProps {
  runId: string;
  loadRun: (id: string) => Promise<InventoryRunDetails>;
  locations: readonly LocationOption[];
  onClose: () => void;
  onSubmit: (input: RunInput, etag?: string) => Promise<RunWriteResult>;
}

interface Loaded {
  run: InventoryRunDetails | null;
  /** Bumped on every (re-)read; remounts the form with the current values. */
  version: number;
  /** The notice of the last save (conflict) shown above the form. */
  notice?: string;
}

/** Edit mode: reads the run, then renders the form; a 412 re-reads it and shows the current values. */
function EditRun({ runId, loadRun, locations, onClose, onSubmit }: EditRunProps) {
  const [loaded, setLoaded] = useState<Loaded>({ run: null, version: 0 });
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let cancelled = false;
    loadRun(runId).then(
      (run) => {
        if (!cancelled) setLoaded((current) => ({ ...current, run }));
      },
      () => {
        if (!cancelled) setFailed(true);
      },
    );
    return () => {
      cancelled = true;
    };
  }, [loadRun, runId, loaded.version]);

  if (failed) {
    return <ViewState kind="error" text={t("inventory.loadFailed")} />;
  }
  if (!loaded.run) {
    return <ViewState kind="loading" />;
  }
  const run = loaded.run;
  return (
    <RunForm
      key={loaded.version}
      mode="edit"
      locations={locations}
      initial={{ locationId: run.location.id, inventoryDate: run.inventoryDate }}
      currentLocation={run.location}
      etag={run.etag}
      locked={run.hasEntries}
      notice={loaded.notice}
      onClose={onClose}
      onSubmit={onSubmit}
      onConflict={() =>
        // Back to loading: the form remounts with the values read again.
        setLoaded((current) => ({
          run: null,
          version: current.version + 1,
          notice: t("inventory.conflict"),
        }))
      }
    />
  );
}

interface RunFormProps {
  mode: "add" | "edit";
  locations: readonly LocationOption[];
  initial: { locationId: string; inventoryDate: string };
  /** Edit mode: the run's own location, offered even when it is deactivated. */
  currentLocation?: { id: string; name: string; isActive: boolean };
  etag?: string;
  /** The run has entries: location and Stichtag are shown read-only. */
  locked: boolean;
  notice?: string;
  unbookedRuns?: readonly UnbookedRun[];
  onClose: () => void;
  onSubmit: (input: RunInput, etag?: string) => Promise<RunWriteResult>;
  onConflict?: () => void;
}

function RunForm({
  mode,
  locations,
  initial,
  currentLocation,
  etag,
  locked,
  notice,
  unbookedRuns,
  onClose,
  onSubmit,
  onConflict,
}: RunFormProps) {
  const formRef = useRef<HTMLFormElement>(null);
  const uid = useId();
  const locationButtonId = `${uid}-location`;
  const locationLabelId = `${uid}-location-label`;
  const locationErrorId = `${uid}-location-error`;
  const dateId = `${uid}-date`;
  const dateErrorId = `${uid}-date-error`;
  const alertId = `${uid}-alert`;
  const [locationId, setLocationId] = useState(initial.locationId);
  const [inventoryDate, setInventoryDate] = useState(initial.inventoryDate);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [formError, setFormError] = useState<string | undefined>(notice);
  const [saving, setSaving] = useState(false);

  // Focus the first field on mount (the read-only state focuses "Abbrechen").
  useEffect(() => {
    formRef.current?.querySelector<HTMLElement>("button[aria-haspopup], input, button")?.focus();
  }, []);

  const options: SelectOption[] = locations
    .filter((l) => l.isActive || l.id === currentLocation?.id)
    .map((l) => ({ value: l.id, label: l.name, isActive: l.isActive }));
  const selectedName =
    locations.find((l) => l.id === locationId)?.name ??
    (currentLocation?.id === locationId ? currentLocation.name : undefined);

  // Add mode only: the location's existing unbooked run, shown at the location field whatever the date is.
  const existingRun =
    mode === "add" && locationId !== ""
      ? unbookedRuns?.find((run) => run.locationId === locationId)
      : undefined;
  const existingRunText = existingRun
    ? t("inventory.refusal.runExists", {
        location: existingRun.locationName,
        date: formatCalendarDate(existingRun.inventoryDate),
      })
    : undefined;
  const locationError = existingRunText ?? errors.location;

  const validate = (date: string): FieldErrors => {
    const next: FieldErrors = {};
    if (locationId === "") {
      next.location = t("inventory.dialog.error.location");
    } else if (existingRunText !== undefined) {
      next.location = existingRunText;
    }
    if (!ISO_DATE.test(date)) {
      next.date = t("inventory.dialog.error.date");
    }
    return next;
  };

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (saving || locked) {
      return;
    }
    // Safari can show a date in an empty input without an input event; the DOM value is the one the user sees.
    const date =
      (document.getElementById(dateId) as HTMLInputElement | null)?.value ?? inventoryDate;
    setInventoryDate(date);
    const next = validate(date);
    setErrors(next);
    setFormError(undefined);
    if (Object.keys(next).length > 0) {
      document.getElementById(next.location !== undefined ? locationButtonId : dateId)?.focus();
      return;
    }
    setSaving(true);
    let result: RunWriteResult;
    try {
      result = await onSubmit({ locationId, inventoryDate: date }, etag);
    } catch {
      result = { kind: "failed" };
    }
    setSaving(false);
    switch (result.kind) {
      case "saved":
        onClose();
        return;
      case "gone":
        onClose();
        return;
      case "conflict":
        onConflict?.();
        return;
      case "invalid": {
        const mapped: FieldErrors = {};
        if (result.errors.locationId) mapped.location = t("inventory.dialog.error.location");
        if (result.errors.inventoryDate) mapped.date = t("inventory.dialog.error.date");
        if (Object.keys(mapped).length > 0) {
          setErrors(mapped);
        } else {
          setFormError(t("common.saveFailed"));
        }
        return;
      }
      case "refused":
        setFormError(refusalText(result.error, selectedName));
        return;
      default:
        setFormError(t("common.saveFailed"));
    }
  };

  const describedBy = (...ids: (string | undefined)[]) =>
    ids.filter(Boolean).join(" ") || undefined;

  if (locked) {
    return (
      <form ref={formRef} onSubmit={(e) => e.preventDefault()} noValidate>
        <dl className={styles.facts}>
          <dt>{t("inventory.dialog.location")}</dt>
          <dd>{currentLocation?.name ?? initial.locationId}</dd>
          <dt>{t("inventory.dialog.date")}</dt>
          <dd>{formatCalendarDate(inventoryDate)}</dd>
        </dl>
        <p className={styles.hint}>{t("inventory.dialog.locked")}</p>
        {formError && (
          <p id={alertId} role="alert" className={styles.error}>
            {formError}
          </p>
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={onClose}>
            {t("common.cancel")}
          </button>
        </div>
      </form>
    );
  }

  return (
    <form ref={formRef} onSubmit={(event) => void submit(event)} noValidate>
      <div className={styles.field}>
        <label id={locationLabelId} htmlFor={locationButtonId}>
          {t("inventory.dialog.location")}
        </label>
        <SearchableSelect
          id={locationButtonId}
          label={t("inventory.dialog.location")}
          labelledBy={locationLabelId}
          value={locationId}
          onChange={setLocationId}
          options={options}
          invalid={locationError !== undefined}
          describedBy={describedBy(locationError ? locationErrorId : undefined)}
        />
        {locationError && (
          <p id={locationErrorId} className={styles.error}>
            {locationError}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label htmlFor={dateId}>{t("inventory.dialog.date")}</label>
        <input
          id={dateId}
          type="date"
          value={inventoryDate}
          aria-invalid={errors.date !== undefined ? "true" : undefined}
          aria-describedby={describedBy(errors.date ? dateErrorId : undefined)}
          onChange={(event) => setInventoryDate(event.target.value)}
          onBlur={(event) => setInventoryDate(event.currentTarget.value)}
        />
        {errors.date && (
          <p id={dateErrorId} className={styles.error}>
            {errors.date}
          </p>
        )}
      </div>
      {formError && (
        <p id={alertId} role="alert" className={styles.error}>
          {formError}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {saving
            ? t("inventory.dialog.saving")
            : t(mode === "add" ? "inventory.dialog.add" : "inventory.dialog.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onClose}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
