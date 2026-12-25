import { useEffect, useId, useRef, useState } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { t } from "../../../i18n/de";
import { BackLink } from "../../../components/BackLink";
import { DetailsPlaceholder, Fields } from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { formatDate, formatTime } from "../../../components/formatStamp";
import { useDetails } from "../../../components/useDetails";
import { useSession } from "../../../session/sessionContext";
import { DefaultPrinterBadge, PrinterStatusBadge } from "../../printers/PrinterStatusBadge";
import { PrinterQueue } from "../../printers/PrinterQueue";
import {
  formatReportedAt,
  printerStatusText,
  printerTypeText,
  showsDefaultMark,
} from "../../printers/printerTexts";
import type { PrinterStatus } from "../../printers/types";
import { usePrinters } from "../../printers/usePrinters";
import { CertificateDialog } from "./CertificateDialog";
import { InstallCommand } from "./InstallCommand";
import { PrinterFormDialog } from "./PrinterFormDialog";
import { printerHistoryFormat } from "./printerHistory";
import { usePrintersAdmin, type PrinterWithEtag } from "./usePrintersAdmin";
import styles from "./PrinterDetailsPage.module.css";

/** Reads and polls every 5 s while the tab is visible (ui-routes.md "Admin details page"). */
const POLL_MS = 5000;
const DAY_MS = 24 * 60 * 60 * 1000;

/** Admin details page of one printer (`/admin/drucker/:id`): header, Status and Einrichtung groups. */
export default function PrinterDetailsPage() {
  const { id = "" } = useParams();
  const { get, rename, uploadCertificate, setDefault, removeCertificate, remove, history } =
    usePrintersAdmin();
  const { state, version, refresh, retry } = useDetails<PrinterWithEtag>(get, id);
  // The label printers, for the rules of "Löschen" (the default may not go while others exist; the last one warns).
  const printers = usePrinters(POLL_MS);
  const { hasPermission } = useSession();
  const canClear = hasPermission("printers.queue.clear");
  const navigate = useNavigate();
  const location = useLocation();
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  const [renaming, setRenaming] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [defaulting, setDefaulting] = useState(false);
  const [revoking, setRevoking] = useState(false);
  const [deleting, setDeleting] = useState(false);
  // The expiry warnings are judged against the time the page was opened (no clock read during render).
  const [now] = useState(() => Date.now());
  const headingId = useId();
  const setupId = useId();
  const statusId = useId();
  const hintId = useId();
  const queueId = useId();
  const usedById = useId();

  // A message handed over by the list (after creating the printer) is shown once.
  useEffect(() => {
    if ((location.state as { statusMessage?: StatusMessage } | null)?.statusMessage) {
      navigate(location.pathname, { replace: true, state: null });
    }
  }, [location, navigate]);

  // Polls silently; the reference is kept so the interval starts once per page.
  const refreshRef = useRef(refresh);
  useEffect(() => {
    refreshRef.current = refresh;
  });
  useEffect(() => {
    const timer = setInterval(() => {
      if (document.visibilityState !== "hidden") refreshRef.current();
    }, POLL_MS);
    return () => clearInterval(timer);
  }, []);

  const name = state.status === "ready" ? state.details.details.name : null;
  useEffect(() => {
    if (name !== null) document.title = `${name} – KILIAN`;
  }, [name]);

  if (state.status !== "ready") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback="/admin/drucker"
        title={t("printers.title")}
        goneText={t("printers.gone")}
        onRetry={retry}
      />
    );
  }

  const { details, etag } = state.details;
  const { certificate, setup } = details;
  // A receipt printer (Bondrucker, feature 012) has no default mark and no "Als Standard festlegen"; the rules of the
  // default and of the last printer concern the label printers only.
  const isReceipt = details.type === "receipt";
  const reported = details.statusReportedAt
    ? formatReportedAt(details.statusReportedAt)
    : t("printers.details.neverReported");
  const daysLeft = certificate ? (new Date(certificate.notAfter).getTime() - now) / DAY_MS : null;
  // The other label printers decide the rules of "Löschen"; while the list is not known they count as none.
  const listKnown = !printers.loading && !printers.error;
  const others = printers.labelPrinters.filter((printer) => printer.id !== details.id);
  const blockedDefault = showsDefaultMark(details) && listKnown && others.length > 0;
  const lastPrinter = !isReceipt && listKnown && others.length === 0;

  /** A write answered `gone` or `conflict`: leave for the list, or show the new values. */
  const leaveForList = (text: string) =>
    navigate("/admin/drucker", { state: { statusMessage: { tone: "error", text } } });

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback="/admin/drucker" />
      <div className={styles.titleRow}>
        <h1 id={headingId} className={styles.title}>
          <span>{details.name}</span> {showsDefaultMark(details) && <DefaultPrinterBadge />}{" "}
          <PrinterStatusBadge
            status={details.status as PrinterStatus}
            statusMessage={details.statusMessage}
            type={details.type}
          />
        </h1>
        <div className={styles.actions}>
          <button
            tabIndex={0}
            type="button"
            className={styles.secondary}
            onClick={() => setRenaming(true)}
          >
            {t("printers.action.rename")}
          </button>
          {!details.isDefault && !isReceipt && (
            <button
              tabIndex={0}
              type="button"
              className={styles.secondary}
              onClick={() => setDefaulting(true)}
            >
              {t("printers.action.setDefault")}
            </button>
          )}
          <button
            tabIndex={0}
            type="button"
            className={styles.danger}
            disabled={blockedDefault}
            aria-describedby={blockedDefault ? hintId : undefined}
            onClick={() => setDeleting(true)}
          >
            {t("printers.action.delete")}
          </button>
        </div>
        {blockedDefault && (
          <p id={hintId} className={styles.hint}>
            {t("printers.delete.hintDefault")}
          </p>
        )}
      </div>

      <section className={styles.group} aria-labelledby={statusId}>
        <h2 id={statusId}>{t("printers.group.status")}</h2>
        <Fields
          items={[
            [t("printers.list.column.type"), printerTypeText(details.type)],
            [
              t("printers.list.column.status"),
              printerStatusText({
                status: details.status as PrinterStatus,
                statusMessage: details.statusMessage,
                type: details.type,
              }),
            ],
          ]}
        />
        <p>{t("printers.details.lastReported", { dateTime: reported })}</p>
        {details.refusedAttemptAt && (
          <p className={styles.warning}>
            {t("printers.details.refused", {
              date: formatDate(details.refusedAttemptAt),
              time: formatTime(details.refusedAttemptAt),
            })}
          </p>
        )}
      </section>

      <section className={styles.group} aria-labelledby={queueId}>
        <h2 id={queueId}>{t("printers.group.queue")}</h2>
        <PrinterQueue
          printer={details}
          canClear={canClear}
          onMessage={setMessage}
          onChanged={() => refresh()}
        />
      </section>

      {isReceipt && (
        <section className={styles.group} aria-labelledby={usedById}>
          <h2 id={usedById}>{t("printers.group.usedBy")}</h2>
          {details.usedBy && details.usedBy.length > 0 ? (
            <ul className={styles.usedBy}>
              {details.usedBy.map((register) => (
                <li key={register.id}>
                  <Link to={`/admin/kassen/${encodeURIComponent(register.id)}`}>
                    {register.name}
                  </Link>
                </li>
              ))}
            </ul>
          ) : (
            <p>{t("printers.usedBy.empty")}</p>
          )}
        </section>
      )}

      {setup && (
        <section className={styles.group} aria-labelledby={setupId}>
          <h2 id={setupId}>{t("printers.group.setup")}</h2>
          <p>{t("printers.setup.step1")}</p>
          <p>{t("printers.setup.step2")}</p>
          <p>{t("printers.setup.step3")}</p>
          <InstallCommand
            command={setup.installCommand}
            onCopied={() => setMessage({ tone: "success", text: t("printers.setup.copied") })}
            onCopyFailed={() => setMessage({ tone: "error", text: t("printers.setup.copyFailed") })}
          />
          <p>
            {certificate
              ? t("printers.setup.certificate.info", {
                  thumbprint: certificate.thumbprint.slice(0, 8),
                  date: formatDate(certificate.notAfter),
                  uploadedDate: formatDate(certificate.uploadedAt),
                })
              : t("printers.setup.certificate.none")}
          </p>
          {daysLeft !== null && daysLeft < 0 && (
            <p className={styles.warning}>{t("printers.certificate.expired")}</p>
          )}
          {daysLeft !== null && daysLeft >= 0 && daysLeft <= 30 && certificate && (
            <p className={styles.warning}>
              {t("printers.certificate.expiring", { date: formatDate(certificate.notAfter) })}
            </p>
          )}
          <div className={styles.actions}>
            <button
              tabIndex={0}
              type="button"
              className={styles.secondary}
              onClick={() => setUploading(true)}
            >
              {t(certificate ? "printers.setup.renew" : "printers.setup.upload")}
            </button>
            {certificate && (
              <button
                tabIndex={0}
                type="button"
                className={styles.danger}
                onClick={() => setRevoking(true)}
              >
                {t("printers.setup.revoke")}
              </button>
            )}
          </div>
        </section>
      )}

      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...printerHistoryFormat}
      />

      <PrinterFormDialog
        open={renaming}
        mode="rename"
        name={details.name}
        model={details.model}
        onCancel={() => setRenaming(false)}
        onSubmit={(input) => rename(id, input, etag)}
        onDone={(result) => {
          setRenaming(false);
          if (result.kind === "saved") {
            setMessage({
              tone: "success",
              text: t("printers.renamed", { name: result.details.name }),
            });
            refresh();
          } else if (result.kind === "conflict") {
            setMessage({ tone: "warning", text: t("printers.conflict") });
            refresh();
          } else {
            leaveForList(t("printers.gone"));
          }
        }}
      />

      <CertificateDialog
        open={uploading}
        renewal={certificate !== null}
        onCancel={() => setUploading(false)}
        onSubmit={(certificateBase64) => uploadCertificate(id, certificateBase64, etag)}
        onDone={(result) => {
          setUploading(false);
          if (result.kind === "saved") {
            setMessage({
              tone: "success",
              text: t("printers.certificate.uploaded", { name: details.name }),
            });
            refresh();
          } else if (result.kind === "conflict") {
            setMessage({ tone: "warning", text: t("printers.conflict") });
            refresh();
          } else {
            leaveForList(t("printers.gone"));
          }
        }}
      />

      <ConfirmDialog
        open={revoking}
        title={t("printers.revoke.title")}
        body={t("printers.revoke.body")}
        confirmLabel={t("printers.revoke.confirm")}
        tone="danger"
        onCancel={() => setRevoking(false)}
        onConfirm={async () => {
          const result = await removeCertificate(id, etag);
          if (result.kind === "saved") {
            setRevoking(false);
            setMessage({ tone: "success", text: t("printers.revoked", { name: details.name }) });
            refresh();
            return false;
          }
          if (result.kind === "conflict") {
            setRevoking(false);
            setMessage({ tone: "warning", text: t("printers.conflict") });
            refresh();
            return false;
          }
          if (result.kind === "gone") {
            setRevoking(false);
            leaveForList(t("printers.gone"));
            return false;
          }
          // Any other failure keeps the dialog open for a retry.
          setMessage({ tone: "error", text: t("printers.saveFailed") });
          return true;
        }}
      />

      <ConfirmDialog
        open={deleting}
        title={t("printers.delete.title")}
        body={`${t("printers.delete.body", { name: details.name })}${lastPrinter ? ` ${t("printers.delete.bodyLast")}` : ""}`}
        confirmLabel={t("printers.delete.confirm")}
        tone="danger"
        onCancel={() => setDeleting(false)}
        onConfirm={async () => {
          const result = await remove(id, etag);
          if (result.kind === "deleted") {
            navigate("/admin/drucker", {
              state: {
                statusMessage: {
                  tone: "success",
                  text: t("printers.deleted", { name: details.name }),
                },
              },
            });
            return false;
          }
          if (result.kind === "defaultRefused") {
            setDeleting(false);
            setMessage({ tone: "error", text: t("printers.delete.hintDefault") });
            refresh();
            return false;
          }
          if (result.kind === "usedByRegisters") {
            setDeleting(false);
            setMessage({
              tone: "error",
              text: t("printers.refusal.usedByRegisters", { names: result.names.join(", ") }),
            });
            refresh();
            return false;
          }
          if (result.kind === "conflict") {
            setDeleting(false);
            setMessage({ tone: "warning", text: t("printers.conflict") });
            refresh();
            return false;
          }
          if (result.kind === "gone") {
            setDeleting(false);
            leaveForList(t("printers.gone"));
            return false;
          }
          // Refused by the identity provider or any other failure: nothing was deleted, the dialog stays open.
          setMessage({ tone: "error", text: t("printers.saveFailed") });
          return true;
        }}
      />

      <ConfirmDialog
        open={defaulting}
        title={t("printers.setDefault.title")}
        body={t("printers.setDefault.body", { name: details.name })}
        confirmLabel={t("printers.setDefault.confirm")}
        tone="accent"
        onCancel={() => setDefaulting(false)}
        onConfirm={async () => {
          const result = await setDefault(id, etag);
          if (result.kind === "saved") {
            setDefaulting(false);
            setMessage({
              tone: "success",
              text: t("printers.defaultSet", { name: result.details.name }),
            });
            refresh();
            return false;
          }
          if (result.kind === "conflict") {
            setDefaulting(false);
            setMessage({ tone: "warning", text: t("printers.conflict") });
            refresh();
            return false;
          }
          if (result.kind === "gone") {
            setDefaulting(false);
            leaveForList(t("printers.gone"));
            return false;
          }
          // Any other failure keeps the dialog open for a retry.
          setMessage({ tone: "error", text: t("printers.saveFailed") });
          return true;
        }}
      />

      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
