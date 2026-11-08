const euro = new Intl.NumberFormat("de-DE", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** The price as printed on the label: "€ 9,90" (de-DE, thousands separator ".", two decimals). */
export function formatLabelPrice(price: number): string {
  return `€ ${euro.format(price)}`;
}
