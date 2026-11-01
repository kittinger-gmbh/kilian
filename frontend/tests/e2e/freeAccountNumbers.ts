import { expect, type Page } from "@playwright/test";

/**
 * `count` consecutive proceeds account numbers (4000..4999) that no account uses yet. The range has only 1000
 * numbers and the whole run shares one database, so drawing blindly clashes once enough specs have seeded
 * accounts; the clash keeps the "Erlöskonto hinzufügen" dialog open. Reads the accounts as admin first.
 */
export async function freeAccountNumbers(page: Page, count: number): Promise<number[]> {
  const token = (await (await page.request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  const response = await page.request.get("/api/proceeds-accounts", {
    headers: { Authorization: `Bearer ${token.accessToken}` },
  });
  expect(response.status(), "/api/proceeds-accounts").toBe(200);
  const used = new Set(
    ((await response.json()) as { accountNumber: number }[]).map((a) => a.accountNumber),
  );
  const starts: number[] = [];
  for (let first = 4000; first + count - 1 <= 4999; first++) {
    if (Array.from({ length: count }, (_, i) => first + i).every((n) => !used.has(n))) {
      starts.push(first);
    }
  }
  if (starts.length === 0) throw new Error("no free account numbers left");
  const first = starts[Math.floor(Math.random() * starts.length)]!;
  return Array.from({ length: count }, (_, i) => first + i);
}
