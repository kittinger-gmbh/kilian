import { expect, type APIRequestContext } from "@playwright/test";

/**
 * Seeds a tax rate with a random percentage (1,00..98,99 %). Percentages are unique and the whole run shares one
 * database, so a percentage that another spec or an earlier test already used (409) is drawn again. The RKSV category is
 * required once a register is in operation (feature 012); the seeded rates take "special" (Sonderstufe).
 */
export async function seedTaxRate(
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
  throw new Error("no free tax rate percentage");
}
