import { expect, type Page } from "@playwright/test";

/**
 * `count` consecutive proceeds account numbers (4000..4999) that no account uses yet. The range has only 1000
 * numbers and the whole run shares one database, so drawing blindly clashes once enough specs have seeded
 * accounts; the clash keeps the "Erlöskonto hinzufügen" dialog open. Reads the accounts as admin first.
 */
export async function freeAccountNumbers(page: Page, count: number): Promise<number[]> {
  return freeNumbersFrom(page, count, 4000, 4999);
}

/** As `freeAccountNumbers`, for Verrechnungskonten (3000..3999, feature 017). */
export async function freeClearingAccountNumbers(page: Page, count: number): Promise<number[]> {
  return freeNumbersFrom(page, count, 3000, 3999);
}

async function freeNumbersFrom(
  page: Page,
  count: number,
  min: number,
  max: number,
): Promise<number[]> {
  const used = new Set(
    (await readAll<{ accountNumber: number }>(page, "/api/proceeds-accounts")).map(
      (a) => a.accountNumber,
    ),
  );
  const starts: number[] = [];
  for (let first = min; first + count - 1 <= max; first++) {
    if (Array.from({ length: count }, (_, i) => first + i).every((n) => !used.has(n))) {
      starts.push(first);
    }
  }
  if (starts.length === 0) throw new Error("no free account numbers left");
  const first = starts[Math.floor(Math.random() * starts.length)]!;
  return Array.from({ length: count }, (_, i) => first + i);
}

/**
 * `count` different tax rates in 0,01..99,99 % that no rate uses yet and that are not 7,5 / 10 / 20. Percentages are
 * unique in the database the whole run shares, so a blind draw can clash with a rate another spec created.
 */
export async function freeTaxRates(page: Page, count: number): Promise<number[]> {
  const used = new Set(
    (await readAll<{ percentage: number }>(page, "/api/tax-rates")).map((r) =>
      Math.round(Number(r.percentage) * 100),
    ),
  );
  [750, 1000, 2000].forEach((cents) => used.add(cents));
  const rates: number[] = [];
  while (rates.length < count) {
    const cents = 1 + Math.floor(Math.random() * 9999);
    if (!used.has(cents)) {
      used.add(cents);
      rates.push(cents / 100);
    }
  }
  return rates;
}

async function readAll<T>(page: Page, path: string): Promise<T[]> {
  const token = (await (await page.request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  const response = await page.request.get(path, {
    headers: { Authorization: `Bearer ${token.accessToken}` },
  });
  expect(response.status(), path).toBe(200);
  return (await response.json()) as T[];
}
