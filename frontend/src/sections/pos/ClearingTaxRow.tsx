import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import type { Money } from "./types";

/**
 * The row of the amounts on a Verrechnungskonto in a tax table (feature 017): a gross amount only, without net and tax,
 * so that the gross amounts add up to what was paid. The caller shows it only when there are such lines.
 */
export function ClearingTaxRow({ gross }: { gross: Money }) {
  return (
    <tr>
      <td>{t("pos.clearing.label")}</td>
      <td className={tableStyles.numeric} data-label={t("pos.tax.gross")}>
        {formatEuro(gross)}
      </td>
      <td className={tableStyles.numeric} data-label={t("pos.tax.net")}>
        –
      </td>
      <td className={tableStyles.numeric} data-label={t("pos.tax.tax")}>
        –
      </td>
    </tr>
  );
}
