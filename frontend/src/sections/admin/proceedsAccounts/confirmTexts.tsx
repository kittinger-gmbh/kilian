import { Link } from "react-router";
import type { ConfirmOutcomeTexts, ConfirmTexts } from "../../../components/AdminListPage";
import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "./accountNumber";

/** Which confirmation a proceeds account action shows; decides texts and the confirm button tone. */
export type ProceedsAccountConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<ProceedsAccountConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/**
 * Title, body, confirm label and tone for one action. Deactivating adds the sentence about the
 * categories that keep the account (omitted for none, singular for one).
 */
export function confirmTexts(
  kind: ProceedsAccountConfirmKind,
  accountNumber: number,
  accountName: string,
  categoryCount: number,
): ConfirmTexts {
  const name = formatAccountLabel(accountNumber, accountName);
  const usedBy =
    kind === "deactivate" && categoryCount > 0
      ? ` ${categoryCount === 1 ? t("proceedsAccounts.deactivate.usedBy.one") : t("proceedsAccounts.deactivate.usedBy.other", { count: categoryCount })}`
      : "";
  return {
    title: t(`proceedsAccounts.${kind}.title`, { name }),
    body: `${t(`proceedsAccounts.${kind}.body`)}${usedBy}`,
    confirmLabel: t(`proceedsAccounts.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** What the texts need of an account (the list item and the details response both have it). */
interface AccountForTexts {
  accountNumber: number | string;
  name: string;
  categoryCount: number | string;
}

const labelOf = (account: AccountForTexts) =>
  formatAccountLabel(Number(account.accountNumber), account.name);

const doneKeys = {
  delete: "proceedsAccounts.deleted",
  deactivate: "proceedsAccounts.deactivated",
  reactivate: "proceedsAccounts.reactivated",
} as const;

/** The dialog and the messages after a confirmed account action (list and details page). */
export const proceedsAccountOutcomeTexts: ConfirmOutcomeTexts<AccountForTexts> = {
  confirm: (kind, _name, account) =>
    confirmTexts(kind, Number(account.accountNumber), account.name, Number(account.categoryCount)),
  done: (kind, account) => t(doneKeys[kind], { name: labelOf(account) }),
  conflict: t("proceedsAccounts.conflict"),
  gone: t("proceedsAccounts.gone"),
  refused: (result) =>
    result.code === "inUse" ? (
      result.count === 1 ? (
        t("proceedsAccounts.inUse.one")
      ) : (
        t("proceedsAccounts.inUse.other", { count: result.count })
      )
    ) : (
      // Stays until closed; the link leads to the tax rate that has to be reactivated first.
      <>
        {t("proceedsAccounts.reactivationBlocked.before")}
        <Link to={`/admin/steuersaetze/${result.blockedBy?.id}`}>{result.blockedBy?.label}</Link>
        {t("proceedsAccounts.reactivationBlocked.after")}
      </>
    ),
};

/** The accessible names of the row actions of one account. */
export const proceedsAccountActionLabels = (account: AccountForTexts) => {
  const name = labelOf(account);
  return {
    edit: t("proceedsAccounts.action.edit.label", { name }),
    deactivate: t("proceedsAccounts.action.deactivate.label", { name }),
    reactivate: t("proceedsAccounts.action.reactivate.label", { name }),
    delete: t("proceedsAccounts.action.delete.label", { name }),
  };
};
