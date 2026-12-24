import { useEffect, useState } from "react";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import { cardTerminalStatusText } from "../cardTerminals/cardTerminalStatus";
import type { ReceiptPrinterRef } from "./types";
import type {
  AccountOption,
  CardTerminalOption,
  EditableRegister,
  LocationOption,
} from "./RegisterFormDialog";

interface RegisterOptionsInput {
  /** Edit mode: the register whose location, account and terminal stay selectable when inactive. */
  initial?: EditableRegister;
  loadLocations: () => Promise<LocationOption[]>;
  loadAccounts: () => Promise<AccountOption[]>;
  loadCardTerminals: () => Promise<CardTerminalOption[]>;
  loadReceiptPrinters: () => Promise<ReceiptPrinterRef[]>;
}

/** Loads the locations, accounts and card terminals of the register form and builds the select options. */
export function useRegisterOptions({
  initial,
  loadLocations,
  loadAccounts,
  loadCardTerminals,
  loadReceiptPrinters,
}: RegisterOptionsInput) {
  const [locations, setLocations] = useState<LocationOption[]>([]);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [terminals, setTerminals] = useState<CardTerminalOption[]>([]);
  const [receiptPrinters, setReceiptPrinters] = useState<ReceiptPrinterRef[]>([]);
  const initialLocationId = initial?.location.id;
  const initialAccountId = initial?.account.id;
  const initialCardTerminal = initial?.cardTerminal ?? null;
  // The card terminals load on their own: a failure leaves only "Kein Kartenterminal" and does not block the form.
  useEffect(() => {
    let cancelled = false;
    loadCardTerminals().then(
      (all) => {
        if (!cancelled) setTerminals(all);
      },
      () => {
        // Only "Kein Kartenterminal" is offered; saving keeps the register's terminal unchanged.
      },
    );
    return () => {
      cancelled = true;
    };
  }, [loadCardTerminals]);
  // The receipt printers of the Bondrucker field (feature 012). Without them the field offers none, and the form
  // still saves (the register then keeps no Bondrucker).
  useEffect(() => {
    let cancelled = false;
    loadReceiptPrinters().then(
      (printers) => {
        if (!cancelled) setReceiptPrinters(printers);
      },
      () => {
        // The field shows the empty state; the printers are not listed.
      },
    );
    return () => {
      cancelled = true;
    };
  }, [loadReceiptPrinters]);
  // Only active locations and accounts are offered; the one the register has already stays selectable.
  useEffect(() => {
    let cancelled = false;
    Promise.all([loadLocations(), loadAccounts()]).then(
      ([all, assets]) => {
        if (cancelled) return;
        setLocations(all.filter((l) => l.isActive || l.id === initialLocationId));
        setAccounts(assets.filter((a) => a.isActive || a.id === initialAccountId));
      },
      () => {
        // The selects stay empty; saving then reports the failure.
      },
    );
    return () => {
      cancelled = true;
    };
  }, [loadLocations, loadAccounts, initialLocationId, initialAccountId]);

  const inactive = (text: string) => `${text} (${t("common.status.inactive")})`;
  const locationOptions = locations.map((l) => ({
    value: l.id,
    label: l.isActive ? l.name : inactive(l.name),
  }));
  const accountOptions = accounts.map((a) => {
    const label = formatAccountLabel(a.accountNumber, a.name);
    return { value: a.id, label: a.isActive ? label : inactive(label) };
  });
  // The register's own terminal stays selectable even when it is no longer active.
  const terminalChoices =
    initialCardTerminal && !terminals.some((terminal) => terminal.id === initialCardTerminal.id)
      ? [...terminals, initialCardTerminal]
      : terminals;
  const terminalOptions = [
    { value: "", label: t("registers.form.noCardTerminal") },
    ...terminalChoices.map((terminal) => ({
      value: terminal.id,
      label: t("cardTerminals.option", {
        name: terminal.name,
        status: cardTerminalStatusText(terminal.status),
      }),
    })),
  ];

  return { locations, accounts, locationOptions, accountOptions, terminalOptions, receiptPrinters };
}
