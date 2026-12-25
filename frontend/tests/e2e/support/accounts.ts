import { expect, type APIRequestContext } from "@playwright/test";

// Proceeds account numbers are unique and lie in 4000–4999 (specs/003-tax-accounts-categories/data-model.md).
// Specs run in parallel and the database keeps accounts that an earlier run did not delete, so a number is only
// picked from the ones the API does not list yet. A race between two workers still gives a 409 `duplicate`:
// the API creates retry with a fresh free number, the UI flows pick their numbers right before they open the dialog.
const MIN_NUMBER = 4000;
const MAX_NUMBER = 4999;

/** Set-up and clean-up only, as Admin, through the API. */
export async function adminHeaders(request: APIRequestContext): Promise<Record<string, string>> {
  const token = (await (await request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  return { Authorization: `Bearer ${token.accessToken}` };
}

/** Numbers 4000–4999 that no proceeds account (active or deactivated) uses yet. The list endpoint is not paged. */
async function takenAccountNumbers(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<Set<number>> {
  const response = await request.get("/api/proceeds-accounts", { headers });
  expect(response.status(), "GET /api/proceeds-accounts").toBe(200);
  const accounts = (await response.json()) as { accountNumber: number }[];
  return new Set(accounts.map((account) => account.accountNumber));
}

/**
 * Returns `count` free account numbers. Without `consecutive` they are distinct and random. With `consecutive`
 * they are `first, first + 1, …`, starting at a random position where that many numbers are all free.
 */
export async function freeAccountNumbers(
  request: APIRequestContext,
  headers: Record<string, string>,
  count = 1,
  consecutive = false,
): Promise<number[]> {
  const taken = await takenAccountNumbers(request, headers);
  if (consecutive) {
    const starts: number[] = [];
    for (let first = MIN_NUMBER; first + count - 1 <= MAX_NUMBER; first++) {
      const run = Array.from({ length: count }, (_, i) => first + i);
      if (run.every((number) => !taken.has(number))) starts.push(first);
    }
    if (starts.length === 0)
      throw new Error(`No ${count} consecutive free proceeds account numbers`);
    const first = starts[Math.floor(Math.random() * starts.length)]!;
    return Array.from({ length: count }, (_, i) => first + i);
  }
  const free: number[] = [];
  for (let number = MIN_NUMBER; number <= MAX_NUMBER; number++) {
    if (!taken.has(number)) free.push(number);
  }
  if (free.length < count)
    throw new Error(`Only ${free.length} free proceeds account numbers left`);
  const picked: number[] = [];
  while (picked.length < count) {
    const number = free.splice(Math.floor(Math.random() * free.length), 1)[0]!;
    picked.push(number);
  }
  return picked;
}

/** One free account number (see `freeAccountNumbers`). */
export async function freeAccountNumber(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<number> {
  const [number] = await freeAccountNumbers(request, headers, 1);
  return number!;
}

/**
 * Creates a tax rate with a random percentage in 1,00–98,99 %. Percentages are unique and parallel specs as well as
 * earlier runs leave rates behind, so a 409 `duplicate` draws again. The RKSV category is required once a register is in
 * operation (feature 012); these rates take "special" (Sonderstufe).
 */
export async function createTaxRate(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<{ id: string }> {
  for (let attempt = 0; attempt < 30; attempt++) {
    const response = await request.post("/api/tax-rates", {
      headers,
      data: { percentage: (100 + Math.floor(Math.random() * 9800)) / 100, rksvCategory: "special" },
    });
    if (response.status() === 201) return (await response.json()) as { id: string };
    expect(response.status(), "/api/tax-rates").toBe(409);
  }
  throw new Error("no free tax rate");
}
