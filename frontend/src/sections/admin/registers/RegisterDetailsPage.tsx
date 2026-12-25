import { useState } from "react";
import { Link, useParams } from "react-router";
import { AdminRowActions } from "../../../components/AdminListPage";
import {
  AdminDetailsPage,
  useAdminDetails,
  useDetailsConfirm,
} from "../../../components/AdminDetailsPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { DetailsHeader, StatusAndStamps } from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { StatusBar } from "../../../components/StatusBar";
import { t } from "../../../i18n/de";
import { formatEuro } from "../../../lib/formatEuro";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { cardTerminalStatusText } from "../cardTerminals/cardTerminalStatus";
import { printerStatusText } from "../../printers/printerTexts";
import type { ReceiptPrinterRef } from "./types";
import { RegisterTabs } from "./RegisterTabs";
import { useAdminResourceApi } from "../useAdminResource";
import { registerActionLabels, registerOutcomeTexts } from "./confirmTexts";
import { RegisterFormDialog, type RegisterFormValues } from "./RegisterFormDialog";
import { registerHistoryFormat } from "./registerHistory";
import {
  registerResource,
  useRegisterFormLoaders,
  type RegisterWriteResult,
} from "./registerResource";
import { formatDayIso } from "./formatDay";

const LIST_PATH = "/admin/kassen";

/** The Bondrucker of a register: a link to its printer and its status text, or "Kein Bondrucker" (feature 012). */
function receiptPrinterText(printer: ReceiptPrinterRef | null | undefined) {
  if (!printer) {
    return t("registers.form.noReceiptPrinterOption");
  }
  return (
    <>
      <Link to={`/admin/drucker/${encodeURIComponent(printer.id)}`}>{printer.name}</Link>
      {` – ${printerStatusText({ status: printer.status, statusMessage: printer.statusMessage, type: "receipt" })}`}
    </>
  );
}

/** Details of one register (`/admin/kassen/:id`): figures, stamps, actions and the expanded history. */
export default function RegisterDetailsPage() {
  const { id = "" } = useParams();
  const { api, get, update, setActive, remove, history } = useAdminResourceApi(registerResource);
  const { loadLocations, loadAccounts, loadCardTerminals, loadReceiptPrinters, loadRegister } =
    useRegisterFormLoaders(api, get);
  const page = useAdminDetails(
    get,
    id,
    LIST_PATH,
    (details) => details.name,
    t("registers.details.title"),
  );
  const [editing, setEditing] = useState(false);
  const register = page.state.status === "ready" ? page.state.details : null;
  const dialogProps = useDetailsConfirm(
    page,
    register,
    (kind) =>
      kind === "delete"
        ? remove(id, register?.etag ?? "")
        : setActive(id, kind === "reactivate", register?.etag ?? ""),
    registerOutcomeTexts,
  );

  const submit = async (
    values: RegisterFormValues,
    registerId?: string,
    etag?: string,
  ): Promise<RegisterWriteResult> => {
    const result = await update(registerId ?? id, values, etag ?? "");
    if (result.kind === "saved") {
      page.setMessage({ tone: "success", text: t("registers.saved", { name: values.name }) });
      page.refresh();
    }
    return result;
  };

  return (
    <AdminDetailsPage
      state={page.state}
      listPath={LIST_PATH}
      title={t("registers.details.title")}
      goneText={t("registers.details.gone")}
      onRetry={page.retry}
      headingId={page.headingId}
    >
      {(details) => (
        <>
          <DetailsHeader
            headingId={page.headingId}
            title={details.name}
            isActive={details.isActive}
          >
            <AdminRowActions
              isActive={details.isActive}
              labels={registerActionLabels(details.name)}
              onEdit={() => setEditing(true)}
              onAsk={page.setPending}
            />
          </DetailsHeader>
          <RegisterTabs registerId={id} current="master" />
          <StatusAndStamps
            isActive={details.isActive}
            extra={[
              [t("registers.fact.location"), details.location.name],
              [
                t("registers.fact.account"),
                formatAccountLabel(Number(details.account.accountNumber), details.account.name),
              ],
              [t("registers.fact.receiptPrinter"), receiptPrinterText(details.receiptPrinter)],
              [t("registers.fact.balance"), formatEuro(Number(details.balance))],
              [
                t("registers.fact.cardTerminal"),
                details.cardTerminal
                  ? t("cardTerminals.option", {
                      name: details.cardTerminal.name,
                      status: cardTerminalStatusText(details.cardTerminal.status),
                    })
                  : t("registers.form.noCardTerminal"),
              ],
              [
                t("registers.fact.day"),
                details.dayStatus === "open" && details.openDayDate
                  ? t("registers.dayStatus.open", { date: formatDayIso(details.openDayDate) })
                  : t("registers.dayStatus.none"),
              ],
            ]}
            created={details.created}
            lastChanged={details.lastChanged}
          />
          <HistorySection
            loadHistory={() => history(id)}
            refreshKey={`${id}:${page.version}`}
            {...registerHistoryFormat}
          />
          <ConfirmDialog {...dialogProps} />
          <RegisterFormDialog
            open={editing}
            mode="edit"
            registerId={id}
            onClose={() => setEditing(false)}
            onSubmit={submit}
            loadLocations={loadLocations}
            loadAccounts={loadAccounts}
            loadCardTerminals={loadCardTerminals}
            loadReceiptPrinters={loadReceiptPrinters}
            loadRegister={loadRegister}
            onGone={() => page.leave({ tone: "error", text: t("registers.gone") })}
          />
          <StatusBar message={page.message} onDismiss={() => page.setMessage(null)} />
        </>
      )}
    </AdminDetailsPage>
  );
}
