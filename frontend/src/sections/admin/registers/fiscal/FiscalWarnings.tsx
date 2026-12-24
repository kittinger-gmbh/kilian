import { Link } from "react-router";
import { t } from "../../../../i18n/de";
import { AlertTriangleIcon } from "../../../../components/Icons";
import { stampTime } from "./fiscalTexts";
import type { RegisterFiscal } from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/**
 * The banner list of the tab, one line per code of `warnings` in the server's order (ui-routes.md "Warnings"). The
 * text carries the meaning; the icon repeats it. The action "Als gemeldet markieren" of `outageOver48h` comes with
 * the outage story (T091 and following).
 */
export function FiscalWarnings({
  registerId,
  fiscal,
}: {
  registerId: string;
  fiscal: RegisterFiscal;
}) {
  const lines = fiscal.warnings.flatMap((code) => {
    const line = warningLine(code, registerId, fiscal);
    return line ? [{ code, ...line }] : [];
  });
  if (lines.length === 0) {
    return null;
  }
  return (
    <ul className={styles.warnings} aria-label={t("fiscal.warnings.label")}>
      {lines.map(({ code, text, link }) => (
        <li key={code}>
          <AlertTriangleIcon size={20} />
          <span>
            {text}
            {link && (
              <>
                {" "}
                <Link to={link.to}>{link.label}</Link>
              </>
            )}
          </span>
        </li>
      ))}
    </ul>
  );
}

interface WarningLine {
  text: string;
  link?: { to: string; label: string };
}

function warningLine(code: string, registerId: string, fiscal: RegisterFiscal): WarningLine | null {
  switch (code) {
    case "startReceiptUnchecked":
      return { text: t("fiscal.warning.startReceiptUnchecked") };
    case "yearlyReceiptUnchecked": {
      const open = (fiscal.yearlyReceipts ?? []).find((receipt) => !receipt.checked);
      if (!open) return null;
      const year = Number(open.year);
      return {
        text: t("fiscal.warning.yearlyReceiptUnchecked", { year, nextYear: year + 1 }),
      };
    }
    case "outageOver48h": {
      const outage = fiscal.outages.find((o) => o.over48h && !o.reported);
      if (!outage) return null;
      return {
        text: t("fiscal.warning.outageOver48h", {
          id: fiscal.cashBoxIdentification ?? "–",
          time: stampTime(outage.startedAt),
        }),
      };
    }
    case "exportDue":
      return { text: t("fiscal.warning.exportDue") };
    case "missingRksvCategory":
      return {
        // The names of the tax rates are not part of RegisterFiscal; the link leads to the list with the "RKSV" column.
        text: t("fiscal.warning.missingRksvCategory.generic"),
        link: { to: "/admin/steuersaetze", label: t("fiscal.warning.missingRksvCategory.link") },
      };
    case "noReceiptPrinter":
      return {
        text: t("fiscal.warning.noReceiptPrinter"),
        link: {
          to: `/admin/kassen/${encodeURIComponent(registerId)}`,
          label: t("fiscal.warning.noReceiptPrinter.link"),
        },
      };
    case "companyProfileIncomplete":
      return {
        text: t("fiscal.warning.companyProfileIncomplete"),
        link: {
          to: "/admin/firmendaten",
          label: t("fiscal.warning.companyProfileIncomplete.link"),
        },
      };
    case "scuStepMissing":
      return { text: t("fiscal.warning.scuStepMissing") };
    default:
      return null;
  }
}
