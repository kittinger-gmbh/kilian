import { useId, useRef, useState, type ReactNode } from "react";
import { t } from "../../../../i18n/de";
import { ConfirmDialog } from "../../../../components/ConfirmDialog";
import { CheckCircleIcon } from "../../../../components/Icons";
import type { StatusMessage } from "../../../../components/StatusBar";
import type { Stamp } from "../../../../components/HistoryList";
import { CopyValue } from "./FiscalStatusLine";
import { doneText, refusalText, startReceiptChecked } from "./fiscalTexts";
import {
  useRegisterFiscal,
  type FiscalSettings,
  type FiscalStep,
  type RegisterFiscal,
  type SpecialReceiptResult,
} from "./useRegisterFiscal";
import { formatDate } from "../../../../components/formatStamp";
import styles from "./FiscalTab.module.css";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The warning codes that stop the start receipt, in the order the reasons are named. */
const START_BLOCKERS = [
  "noReceiptPrinter",
  "companyProfileIncomplete",
  "missingRksvCategory",
  "scuStepMissing",
] as const;

type QueueError = { kind: "invalid" } | { kind: "refused"; code: string; register?: string };

function Step({ title, children }: { title: string; children: ReactNode }) {
  return (
    <li className={styles.step}>
      <h3>{title}</h3>
      {children}
    </li>
  );
}

function Done({ stamp }: { stamp: Stamp }) {
  return (
    <p className={styles.done}>
      <CheckCircleIcon size={20} />
      <span>{doneText(stamp)}</span>
    </p>
  );
}

/**
 * Section "Einrichtung": the numbered guide of ui-routes.md "Admin: Kassa › Fiskalisierung". Each step shows a check
 * icon with "Erledigt am {Datum} von {Name}" or its action. Step 6 ("Kassa in FinanzOnline abmelden") appears once the
 * Kassa is stopped (`FiscalRetire`).
 */
export function FiscalGuide({
  registerId,
  fiscal,
  settings,
  etag,
  printing,
  onChanged,
  onMessage,
  onCopy,
  onStartReceipt,
}: {
  registerId: string;
  fiscal: RegisterFiscal;
  settings: FiscalSettings | null;
  /** The register's ETag, `If-Match` of the queue connection. */
  etag: string;
  /** The start receipt is being printed (its print is followed by the tab). */
  printing: boolean;
  /** Reload the tab after a write. */
  onChanged: () => void;
  onMessage: (message: StatusMessage) => void;
  onCopy: (value: string) => void;
  /** The start receipt was recorded; the tab follows its print. */
  onStartReceipt: (result: SpecialReceiptResult) => void;
}) {
  const { connectQueue, markStep, markScuRegistered, createStartReceipt } = useRegisterFiscal();
  const [queueInput, setQueueInput] = useState(fiscal.queueId ?? "");
  const [queueError, setQueueError] = useState<QueueError | null>(null);
  const [checking, setChecking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const receiptId = useRef<string>("");
  const queueFieldId = useId();
  const reasonId = useId();

  const hasStartReceipt = fiscal.startReceipt != null;
  const connected = fiscal.queueId != null;
  const scuStamp = settings?.scuRegistered ?? null;
  const serial = settings?.certificateSerial ?? fiscal.certificateSerial ?? null;
  const checkedStamp = startReceiptChecked(fiscal);
  const cashBox = fiscal.cashBoxIdentification ?? "–";

  const fail = (text: string) => onMessage({ tone: "error", text });

  const connect = async () => {
    const queueId = queueInput.trim();
    if (!UUID.test(queueId)) {
      setQueueError({ kind: "invalid" });
      return;
    }
    setQueueError(null);
    setChecking(true);
    const result = await connectQueue(registerId, queueId, etag);
    setChecking(false);
    if (result.kind === "saved") {
      onChanged();
    } else if (result.kind === "refused") {
      setQueueError({ kind: "refused", code: result.code, register: result.register });
    } else if (result.kind === "invalid") {
      setQueueError({ kind: "invalid" });
    } else if (result.kind === "conflict") {
      onMessage({ tone: "warning", text: t("registers.form.conflict") });
      onChanged();
    } else {
      fail(t(result.kind === "gone" ? "registers.gone" : "common.saveFailed"));
    }
  };

  const mark = async (run: () => Promise<{ kind: string; code?: string }>) => {
    setBusy(true);
    try {
      const result = await run();
      if (result.kind === "saved") {
        onChanged();
      } else if (result.kind === "refused" && result.code) {
        fail(refusalText(result.code));
      } else {
        fail(t("fiscal.actionFailed"));
      }
    } finally {
      setBusy(false);
    }
  };

  const markFiscalStep = (step: FiscalStep) => mark(() => markStep(registerId, step));

  const blockers = [
    ...(connected ? [] : [t("fiscal.setup.startReceipt.blockedNoQueue")]),
    ...START_BLOCKERS.filter((code) => fiscal.warnings.includes(code)).map((code) =>
      code === "missingRksvCategory"
        ? t("fiscal.warning.missingRksvCategory.generic")
        : t(`fiscal.warning.${code}`),
    ),
  ];

  const openConfirm = () => {
    receiptId.current = crypto.randomUUID();
    setConfirming(true);
  };

  /** Resolves `true` when the dialog must stay open (the request failed and can be repeated with the same id). */
  const createReceipt = async (): Promise<boolean> => {
    const result = await createStartReceipt(registerId, receiptId.current);
    if (result.kind === "failed") {
      return true;
    }
    setConfirming(false);
    if (result.kind === "saved") {
      onChanged();
      onStartReceipt(result.data);
    } else if (result.kind === "refused") {
      fail(refusalText(result.code, result.register));
      onChanged();
    } else {
      fail(t("fiscal.actionFailed"));
    }
    return false;
  };

  return (
    <section className={styles.group} aria-labelledby={`${queueFieldId}-title`}>
      <h2 id={`${queueFieldId}-title`}>{t("fiscal.setup.title")}</h2>
      <ol className={styles.steps}>
        <Step title={t("fiscal.setup.step1.title")}>
          <div className={styles.queueForm}>
            <div className={styles.queueField}>
              <label htmlFor={queueFieldId}>{t("fiscal.setup.queueId")}</label>
              <input
                id={queueFieldId}
                type="text"
                value={queueInput}
                readOnly={hasStartReceipt}
                autoComplete="off"
                spellCheck={false}
                onChange={(event) => setQueueInput(event.target.value)}
              />
            </div>
            {!hasStartReceipt && (
              <button
                tabIndex={0}
                type="button"
                className={styles.secondary}
                disabled={checking || queueInput.trim() === ""}
                onClick={() => void connect()}
              >
                {t("fiscal.setup.connect")}
              </button>
            )}
          </div>
          {checking && <p role="status">{t("fiscal.setup.checking")}</p>}
          {queueError && (
            <p className={styles.error} role="alert" data-testid="fiscal-queue-error">
              {queueError.kind === "invalid"
                ? t("fiscal.setup.queueIdInvalid")
                : refusalText(queueError.code, queueError.register)}
            </p>
          )}
          {connected && (
            <p className={styles.done}>
              <CheckCircleIcon size={20} />
              <span>{t("fiscal.setup.step1.connected", { id: cashBox })}</span>
            </p>
          )}
          {hasStartReceipt && <p className={styles.hint}>{t("fiscal.setup.queueLocked")}</p>}
        </Step>

        <Step title={t("fiscal.setup.step2.title")}>
          <p>{t("fiscal.setup.scu.kind")}</p>
          <p className={styles.valueLine}>
            <span>
              {serial
                ? t("fiscal.setup.scu.serial", { serial })
                : t("fiscal.setup.scu.serialPending")}
            </span>
            {serial && (
              <CopyValue label={t("fiscal.setup.scu.serialLabel")} value={serial} onCopy={onCopy} />
            )}
          </p>
          <p className={styles.hint}>{t("fiscal.setup.scu.note")}</p>
          {scuStamp ? (
            <Done stamp={scuStamp} />
          ) : (
            <button
              tabIndex={0}
              type="button"
              className={styles.secondary}
              disabled={busy}
              onClick={() => void mark(markScuRegistered)}
            >
              {t("fiscal.setup.markDone")}
            </button>
          )}
        </Step>

        <Step title={t("fiscal.setup.step3.title")}>
          {connected ? (
            <>
              <p className={styles.valueLine}>
                <span>{t("fiscal.setup.registerId", { id: cashBox })}</span>
                {fiscal.cashBoxIdentification && (
                  <CopyValue
                    label={t("fiscal.setup.registerId.label")}
                    value={fiscal.cashBoxIdentification}
                    onCopy={onCopy}
                  />
                )}
              </p>
              <p>{t("fiscal.setup.aesKey", { queue: fiscal.queueId ?? "–" })}</p>
              {fiscal.steps.fonRegistered ? (
                <Done stamp={fiscal.steps.fonRegistered} />
              ) : (
                <button
                  tabIndex={0}
                  type="button"
                  className={styles.secondary}
                  disabled={busy}
                  onClick={() => void markFiscalStep("fonRegistered")}
                >
                  {t("fiscal.setup.markDone")}
                </button>
              )}
            </>
          ) : (
            <p className={styles.hint}>{t("fiscal.setup.startReceipt.blockedNoQueue")}</p>
          )}
        </Step>

        <Step title={t("fiscal.setup.step4.title")}>
          {fiscal.startReceipt ? (
            <p className={styles.done}>
              <CheckCircleIcon size={20} />
              <span>
                {t("fiscal.setup.startReceipt.created", {
                  number: fiscal.startReceipt.receiptNumber ?? "–",
                  date: formatDate(fiscal.startReceipt.recordedAt),
                })}
              </span>
            </p>
          ) : (
            <>
              <button
                tabIndex={0}
                type="button"
                className={styles.primary}
                disabled={blockers.length > 0}
                aria-describedby={blockers.length > 0 ? reasonId : undefined}
                onClick={openConfirm}
              >
                {t("fiscal.setup.startReceipt.create")}
              </button>
              {blockers.length > 0 && (
                <p id={reasonId} className={styles.hint}>
                  {blockers.join(" ")}
                </p>
              )}
            </>
          )}
          {printing && <p role="status">{t("fiscal.setup.startReceipt.printing")}</p>}
        </Step>

        <Step title={t("fiscal.setup.step5.title")}>
          {fiscal.startReceipt &&
            /* TODO(T078): show the start receipt image (`getReceiptImage`, alt "Beleg {Nr}") here once the endpoint exists. */
            (checkedStamp ? (
              <Done stamp={checkedStamp} />
            ) : (
              <>
                <p>{t("fiscal.setup.startReceipt.checkHint")}</p>
                <button
                  tabIndex={0}
                  type="button"
                  className={styles.secondary}
                  disabled={busy}
                  onClick={() => void markFiscalStep("startReceiptChecked")}
                >
                  {t("fiscal.setup.startReceipt.checked")}
                </button>
              </>
            ))}
        </Step>

        {fiscal.status === "stopped" && (
          <Step title={t("fiscal.setup.step6.title")}>
            {fiscal.steps.fonDeregistered ? (
              <Done stamp={fiscal.steps.fonDeregistered} />
            ) : (
              <button
                tabIndex={0}
                type="button"
                className={styles.secondary}
                disabled={busy}
                onClick={() => void markFiscalStep("fonDeregistered")}
              >
                {t("fiscal.setup.markDone")}
              </button>
            )}
          </Step>
        )}
      </ol>
      <ConfirmDialog
        open={confirming}
        title={t("fiscal.setup.startReceipt.confirmTitle")}
        body={t("fiscal.setup.startReceipt.confirmBody")}
        confirmLabel={t("fiscal.setup.startReceipt.create")}
        tone="accent"
        onCancel={() => setConfirming(false)}
        onConfirm={createReceipt}
      />
    </section>
  );
}
