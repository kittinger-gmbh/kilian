import type { useClosingsApi } from "./useClosingsApi";
import type { usePosApi } from "./usePosApi";
import type { DayClosing, RegisterOverview, RegisterTransaction } from "./types";

/** Receipts per page (contract: paged 50, newest first). */
export const PAGE_SIZE = 50;

/** Every deposit and withdrawal of the day: the pages of `group=cashMovements` until all are read. */
async function loadMovements(
  api: ReturnType<typeof usePosApi>,
  registerId: string,
  date: string | undefined,
  first: RegisterOverview,
): Promise<RegisterTransaction[]> {
  const all = [...first.transactions];
  for (let next = first.page + 1; all.length < first.totalCount && next < 1000; next += 1) {
    const more = await api.getOverview(registerId, { date, page: next, group: "cashMovements" });
    if (more.transactions.length === 0) break;
    all.push(...more.transactions);
  }
  return all;
}

/**
 * Everything the day screen shows: the receipts of the page asked for, every movement of the day and the closing record
 * of a closed day (null while unknown).
 */
export async function loadDayReview(
  api: ReturnType<typeof usePosApi>,
  closingsApi: ReturnType<typeof useClosingsApi>,
  registerId: string,
  date: string | undefined,
  page: number,
): Promise<{
  overview: RegisterOverview;
  movements: RegisterTransaction[];
  closing: DayClosing | null;
}> {
  const overview = await api.getOverview(registerId, { date, page, group: "receipts" });
  const movementsFirst = await api.getOverview(registerId, {
    date,
    page: 1,
    group: "cashMovements",
  });
  const movements = await loadMovements(api, registerId, date, movementsFirst);
  let closing: DayClosing | null = null;
  const closingId = overview.day?.status === "closed" ? overview.day.closingId : null;
  if (closingId) {
    for (let next = 1; closing === null && next < 100; next += 1) {
      const list = await closingsApi.listClosings(registerId, next);
      closing = list.items.find((item) => item.id === closingId) ?? null;
      if (list.items.length === 0 || next * PAGE_SIZE >= list.totalCount) break;
    }
  }
  return { overview, movements, closing };
}
