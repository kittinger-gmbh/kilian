const rate = new Intl.NumberFormat("de-DE", { maximumFractionDigits: 2 });

/** A tax rate or a percent discount as "20 %" (de-DE decimal comma). */
export function formatRate(percent: number): string {
  return `${rate.format(percent)} %`;
}

/** `yyyy-MM-dd` as `dd.MM.yyyy`, read from the string so no time zone shifts the day. */
export function germanDate(isoDay: string): string {
  const [year, month, day] = isoDay.split("-");
  return year && month && day ? `${day}.${month}.${year}` : isoDay;
}
