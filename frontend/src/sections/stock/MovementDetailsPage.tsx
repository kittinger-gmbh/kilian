import { useCallback, useEffect, useId, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { readPrintDialog } from "../labels/printDialogRestore";
import {
  ConflictError,
  NetworkError,
  ApiError,
  SessionExpiredError,
  type MovementRef as ClientMovementRef,
} from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import { BackLink } from "../../components/BackLink";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import tableStyles from "../../components/ListTable.module.css";
import detailsStyles from "../../components/DetailsPage.module.css";
import { PrinterIcon } from "../../components/Icons";
import { HistorySection, type Stamp } from "../../components/HistoryList";
import { formatDate, formatTime } from "../../components/formatStamp";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { BulkLabelPrintDialog } from "../labels/BulkLabelPrintDialog";
import { usePrintAvailability } from "../printers/usePrintAvailability";
import { useSession } from "../../session/sessionContext";
import { runName } from "../inventory/inventoryTexts";
import { formatQuantity, formatSignedQuantity } from "../../lib/formatQuantity";
import { movementHistoryFormat } from "./movementHistory";
import { movementRefName, type MovementNameSource } from "./movementName";
import type { LocationRef, StockMovement, StockMovementLine } from "./types";
import { labelBulkSentToText } from "../labels/labelTexts";
import styles from "./MovementDetailsPage.module.css";
import { Badge } from "../../components/Badge";

const LIST = "/start/lagerbewegungen";

/** "{date}, {time} von {name}" for a stamp of the movement. */
function stampText(stamp: Stamp): string {
  return t("stock.details.stamp", {
    date: formatDate(stamp.at),
    time: formatTime(stamp.at),
    name: stamp.by ?? "",
  });
}

const namesOf = (locations: readonly LocationRef[] | null | undefined) =>
  locations && locations.length > 0 ? locations.map((location) => location.name).join(", ") : "—";

/**
 * The title of a movement: "{Typ} vom {dd.MM.yyyy}, {HH:mm}" from its creation time; an inventory booking is titled
 * "Korrektur vom {effectiveAt}" by its effective time (feature 007, `movementRefName`).
 */
export function movementTitle(movement: StockMovement): string {
  // A sale is named by its booking time: it is created and finalized in one step at the register (feature 010).
  const createdAt =
    movement.type === "sale" && movement.finalized ? movement.finalized.at : movement.created.at;
  return movementRefName({
    type: movement.type,
    createdAt,
    effectiveAt: movement.effectiveAt,
    inventoryRun: movement.inventoryRun,
  });
}

/** The name of another movement (a revert link). */
const refTitle = (ref: MovementNameSource) => movementRefName(ref);

/** The line total of a delivery: the sum of its counts over all locations. */
const lineTotal = (line: StockMovementLine) =>
  (line.counts ?? []).reduce((sum, count) => sum + Number(count.quantity), 0);

/** One line of the read-only table: the article and the quantities the line's type shows. */
function LineCells({ movement, line }: { movement: StockMovement; line: StockMovementLine }) {
  const article = <td className={tableStyles.name}>{line.articleName}</td>;
  if (movement.type === "delivery") {
    const counts = new Map(
      (line.counts ?? []).map((count) => [count.locationId, Number(count.quantity)]),
    );
    const total = lineTotal(line);
    return (
      <>
        {article}
        {(movement.locations ?? []).map((location) => (
          <td key={location.id} className={tableStyles.numeric} data-label={location.name}>
            {counts.has(location.id) ? formatQuantity(counts.get(location.id)!) : ""}
          </td>
        ))}
        <td className={tableStyles.numeric} data-label={t("stock.lines.column.total")}>
          {formatQuantity(total)}
        </td>
      </>
    );
  }
  if (movement.type === "transfer") {
    return (
      <>
        {article}
        <td className={tableStyles.numeric} data-label={t("stock.lines.column.quantity")}>
          {formatQuantity(line.quantity ?? 0)}
        </td>
      </>
    );
  }
  const change = line.quantity ?? 0;
  const base = line.baseStock;
  if (!line.hasStock) {
    // A commission article's sale changes no stock (feature 017, FR-015): the stock columns say so, and the count stays visible.
    return (
      <>
        {article}
        <td className={tableStyles.labelled} data-label={t("stock.lines.column.location")} />
        <td
          colSpan={3}
          className={tableStyles.numeric}
          data-label={t("stock.lines.column.stock")}
        >
          {t("stock.lines.withoutStock")} · {t("stock.lines.countOf", { count: formatQuantity(change) })}
        </td>
      </>
    );
  }
  return (
    <>
      {article}
      <td className={tableStyles.labelled} data-label={t("stock.lines.column.location")}>
        {line.location?.name ?? "—"}
      </td>
      <td className={tableStyles.numeric} data-label={t("stock.lines.column.stock")}>
        {base === undefined || base === null ? "" : formatQuantity(base)}
      </td>
      <td className={tableStyles.numeric} data-label={t("stock.lines.column.newCount")}>
        {base === undefined || base === null ? "" : formatQuantity(base + change)}
      </td>
      <td className={tableStyles.numeric} data-label={t("stock.lines.column.change")}>
        {formatSignedQuantity(change)}
      </td>
    </>
  );
}

/** The header of the read-only table, in the columns of the movement's type. */
function lineHeaders(movement: StockMovement): string[] {
  if (movement.type === "delivery") {
    return [
      t("stock.lines.column.article"),
      ...(movement.locations ?? []).map((location) => location.name),
      t("stock.lines.column.total"),
    ];
  }
  if (movement.type === "transfer") {
    return [t("stock.lines.column.article"), t("stock.lines.column.quantity")];
  }
  return [
    t("stock.lines.column.article"),
    t("stock.lines.column.location"),
    t("stock.lines.column.stock"),
    t("stock.lines.column.newCount"),
    t("stock.lines.column.change"),
  ];
}

/**
 * A finalized movement (`/start/lagerbewegungen/:id`, US7): its data, the read-only lines, the stamps and the history. "Stornieren"
 * creates the revert draft and opens it. Reached from the editor page, which hands over the stored movement.
 */
export function MovementDetailsPage({ movement }: { movement: StockMovement }) {
  const navigate = useNavigate();
  const { hasPermission } = useSession();
  const { api, history } = useResourceApi("/api/stock-movements");
  const headingId = useId();
  const [confirming, setConfirming] = useState(false);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const [conflict, setConflict] = useState<ClientMovementRef | null>(null);
  // "Alle Etiketten drucken" left for the printer page is opened again on return (printDialogRestore.ts).
  const { pathname } = useLocation();
  const [restoringBulk] = useState(() => readPrintDialog("bulk", pathname) !== null);
  const [printingAll, setPrintingAll] = useState(restoringBulk);
  const printHintId = useId();
  const printAvailability = usePrintAvailability();
  const dismiss = useCallback(() => setMessage(null), []);
  // A sale is reversed at the register (a Storno there), never as a stock movement (feature 010).
  const canRevert =
    hasPermission("stockMovements.edit") && !movement.revertedBy && movement.type !== "sale";
  // FR-021a: a finalized delivery (also after revert) offers the bulk print; transfers and corrections never do.
  const canPrintAll =
    movement.type === "delivery" &&
    movement.status === "finalized" &&
    hasPermission("labels.print");
  const printLines = movement.lines.map((line) => ({
    id: line.id,
    articleId: line.article?.id ?? "",
    articleName: line.articleName,
    quantity: lineTotal(line),
    mainEan: line.article?.mainEan ?? null,
  }));
  const anyEan = printLines.some((line) => line.mainEan !== null);
  // ui-routes "Print actions (changed)": no EAN or no printer that can print says why.
  const printHint = !anyEan ? t("labels.bulk.noEan") : printAvailability.hint;
  // The evaluation of an inventory is for Admins (inventory.manage); other users read the name only.
  const canEvaluate = hasPermission("inventory.manage");

  useEffect(() => {
    document.title = `${movementTitle(movement)} – KILIAN`;
  }, [movement]);

  /** Creates the revert draft; resolves `true` when the dialog must stay open (network failure). */
  const revert = async (): Promise<boolean> => {
    try {
      const result = await api.send<StockMovement>(
        "POST",
        `/api/stock-movements/${encodeURIComponent(movement.id)}/revert`,
      );
      if (result.data) {
        setConfirming(false);
        void navigate(`${LIST}/${result.data.id}`);
      }
      return false;
    } catch (error: unknown) {
      if (error instanceof SessionExpiredError) return true;
      setConfirming(false);
      if (error instanceof ConflictError && error.code === "alreadyReverted" && error.movement) {
        setConflict(error.movement);
        return false;
      }
      if (error instanceof NetworkError) {
        setMessage({ tone: "error", text: t("error.network.body") });
        return false;
      }
      setMessage({
        tone: "error",
        text: t("error.unexpected.body", {
          traceId: error instanceof ApiError ? (error.traceId ?? "-") : "-",
        }),
      });
      return false;
    }
  };

  const isDelivery = movement.type === "delivery";
  const isTransfer = movement.type === "transfer";

  return (
    <section className={detailsStyles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <div className={detailsStyles.titleRow}>
        <h1 id={headingId} className={detailsStyles.title}>
          <span>{movementTitle(movement)}</span>{" "}
          {movement.revertedBy?.status === "finalized" ? (
            <Badge tone="danger">{t("stock.status.reverted")}</Badge>
          ) : (
            <Badge tone="success">{t("stock.status.finalized")}</Badge>
          )}
        </h1>
        <div className={detailsStyles.actions}>
          {canPrintAll && (
            <div className={styles.printAll}>
              <button
                type="button"
                tabIndex={0}
                className={styles.outline}
                disabled={!anyEan || !printAvailability.anyAvailable}
                aria-describedby={printHint ? printHintId : undefined}
                onClick={() => setPrintingAll(true)}
              >
                <PrinterIcon size={20} />
                {t("labels.bulk.action")}
              </button>
              {printHint && (
                <p id={printHintId} className={styles.hint}>
                  {printHint}
                </p>
              )}
            </div>
          )}
          {canRevert && (
            <button
              type="button"
              tabIndex={0}
              className={styles.storno}
              onClick={() => setConfirming(true)}
            >
              {t("stock.details.storno")}
            </button>
          )}
        </div>
      </div>

      {conflict && (
        <div className={styles.info} role="status">
          <p>{t("stock.details.alreadyReverted", { title: refTitle(conflict) })}</p>
          <Link to={`${LIST}/${conflict.id}`} className={styles.link}>
            {refTitle(conflict)}
          </Link>
        </div>
      )}

      <dl className={detailsStyles.details}>
        <div>
          <dt>{t("stock.details.field.type")}</dt>
          <dd>{t(`stock.type.${movement.type}`)}</dd>
        </div>
        <div>
          <dt>{t("stock.details.field.reason")}</dt>
          <dd>{movement.reason?.name ?? "—"}</dd>
        </div>
        {isDelivery && (
          <div>
            <dt>{t("stock.details.field.vendor")}</dt>
            <dd>{movement.vendor?.name ?? "—"}</dd>
          </div>
        )}
        {isTransfer && (
          <>
            <div>
              <dt>{t("stock.details.field.from")}</dt>
              <dd>{movement.sourceLocation?.name ?? "—"}</dd>
            </div>
            <div>
              <dt>{t("stock.details.field.to")}</dt>
              <dd>{movement.destinationLocation?.name ?? "—"}</dd>
            </div>
          </>
        )}
        {isDelivery && (
          <div>
            <dt>{t("stock.details.field.locations")}</dt>
            <dd>{namesOf(movement.locations)}</dd>
          </div>
        )}
        {movement.finalized && (
          <div>
            <dt>{t("stock.details.field.finalized")}</dt>
            <dd>{stampText(movement.finalized)}</dd>
          </div>
        )}
        {movement.revertedBy && (
          <div>
            <dt>
              {movement.revertedBy.status === "draft"
                ? t("stock.details.field.revertDraft")
                : t("stock.details.field.revertedBy")}
            </dt>
            <dd>
              <Link to={`${LIST}/${movement.revertedBy.id}`} className={styles.link}>
                {refTitle(movement.revertedBy)}
              </Link>
            </dd>
          </div>
        )}
        {movement.reverts && (
          <div>
            <dt>{t("stock.details.field.reverts")}</dt>
            <dd>
              <Link to={`${LIST}/${movement.reverts.id}`} className={styles.link}>
                {refTitle(movement.reverts)}
              </Link>
            </dd>
          </div>
        )}
      </dl>

      {movement.inventoryRun && (
        <p>
          {canEvaluate ? (
            <Link
              to={`/inventur/${encodeURIComponent(movement.inventoryRun.id)}/auswertung`}
              className={styles.link}
            >
              {t("stock.details.fromInventory", { name: runName(movement.inventoryRun) })}
            </Link>
          ) : (
            t("stock.details.fromInventory", { name: runName(movement.inventoryRun) })
          )}
        </p>
      )}

      {movement.registerTransaction && (
        <p>
          <Link
            to={`/kassa/${encodeURIComponent(movement.registerTransaction.registerId)}/buchungen/${encodeURIComponent(movement.registerTransaction.transactionId)}`}
            className={styles.link}
          >
            {movement.registerTransaction.kind === "cancellation"
              ? t("stock.details.fromCancellation", {
                  number: movement.registerTransaction.number,
                })
              : t("stock.details.fromSale", {
                  number: movement.registerTransaction.number,
                  register: movement.registerTransaction.registerName,
                })}
          </Link>
        </p>
      )}

      <section className={styles.lines} aria-label={t("stock.lines.caption")}>
        <div className={styles.tableWrap}>
          <table className={tableStyles.table}>
            <caption className={tableStyles.visuallyHidden}>{t("stock.lines.caption")}</caption>
            <thead>
              <tr>
                {lineHeaders(movement).map((header, index) => (
                  <th
                    key={`${header}-${index}`}
                    scope="col"
                    className={index > 0 ? tableStyles.numeric : undefined}
                  >
                    {header}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {movement.lines.map((line) => (
                <tr key={line.id}>
                  <LineCells movement={movement} line={line} />
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      {movement.finalized && (
        <div className={detailsStyles.stamps} role="group" aria-label={t("stock.details.stamps")}>
          <dl className={detailsStyles.details}>
            <div>
              <dt>{t("stock.details.field.created")}</dt>
              <dd>{stampText(movement.created)}</dd>
            </div>
            <div>
              <dt>{t("stock.details.field.lastChanged")}</dt>
              <dd>{stampText(movement.lastChanged)}</dd>
            </div>
          </dl>
        </div>
      )}

      <HistorySection
        loadHistory={() => history(movement.id)}
        refreshKey={movement.id}
        {...movementHistoryFormat}
      />

      <ConfirmDialog
        open={confirming}
        title={t("stock.details.stornoTitle")}
        body={t("stock.details.stornoBody", { title: movementTitle(movement) })}
        confirmLabel={t("stock.details.stornoConfirm")}
        tone="accent"
        onCancel={() => setConfirming(false)}
        onConfirm={revert}
      />
      {printingAll && (
        <BulkLabelPrintDialog
          restoring={restoringBulk}
          lines={printLines}
          onClose={() => setPrintingAll(false)}
          onPrinted={({ labelCount, articleCount, printerName }) => {
            setPrintingAll(false);
            setMessage({
              tone: "success",
              text: labelBulkSentToText(labelCount, articleCount, printerName),
            });
          }}
        />
      )}
      <StatusBar message={message} onDismiss={dismiss} />
    </section>
  );
}
