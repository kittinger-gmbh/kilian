/** A day as the API sends it ("2026-11-14") in German form ("14.11.2026"), without a time zone shift. */
export function formatDayIso(day: string): string {
  const [year, month, date] = day.split("-");
  return `${date}.${month}.${year}`;
}
