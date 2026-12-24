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

const GERMAN_MONTHS = [
  "Januar",
  "Februar",
  "März",
  "April",
  "Mai",
  "Juni",
  "Juli",
  "August",
  "September",
  "Oktober",
  "November",
  "Dezember",
];

/** `yyyy-MM` or `yyyy-MM-dd` as "November 2026", read from the string so no time zone shifts the month. */
export function germanMonthYear(isoDay: string): string {
  const [year, month] = isoDay.split("-");
  const name = GERMAN_MONTHS[Number(month) - 1];
  return name && year ? `${name} ${year}` : isoDay;
}
