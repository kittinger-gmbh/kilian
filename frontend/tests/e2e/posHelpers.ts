import AxeBuilder from "@axe-core/playwright";
import { expect, type APIRequestContext, type Page } from "@playwright/test";
import { adminHeaders, freeAccountNumber } from "./support/accounts";
import { putRegisterInOperation } from "./support/fiscal";

/**
 * Helpers of the point of sale E2E specs (feature 010, T011). Set-up goes through the API as Admin; the UI checks run in
 * the viewports below. Names carry a tag so that parallel and repeated runs never clash (one database for the whole run).
 */

/** The three viewports of the Kassa specs: phone, touch tablet landscape and desktop (quickstart). */
export const posViewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  touch1024: { viewport: { width: 1024, height: 768 }, hasTouch: true, isMobile: false },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

/** Touch sizes of design-guidelines section 3p: primary 56 px, other targets 44 px, 8 px between neighbours. */
export interface TouchRules {
  primary: number;
  other: number;
  gap: number;
}

export const posTouchRules: TouchRules = { primary: 56, other: 44, gap: 8 };

/** EAN-13 with the check digit for twelve digits (same helper as the article specs). */
export function ean13(body: string): string {
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 === 0 ? 1 : 3),
    0,
  );
  return body + ((10 - (sum % 10)) % 10);
}

export interface PosSeed {
  headers: Record<string, string>;
  taxRateId: string;
  proceedsAccountId: string;
  assetAccountId: string;
  locationId: string;
  registerId: string;
  registerName: string;
  categoryId: string;
  vendorId: string;
  /** Active articles with their EAN, the first has a 20 % tax rate, the second 10 % (see `seedPosData`). */
  articles: { id: string; name: string; ean: string; sellingPrice: number }[];
}

async function create<T>(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
  data: unknown,
): Promise<T> {
  const response = await request.post(path, { headers, data });
  expect(response.status(), path).toBe(201);
  return (await response.json()) as T;
}

/**
 * The tax rate with exactly this percentage: created, or the one an earlier run or a parallel worker created (percentages
 * are unique, a 409 means it exists). The 10 % and 20 % rates are never changed by other specs (see `freeMasterData.ts`).
 */
async function taxRate(
  request: APIRequestContext,
  headers: Record<string, string>,
  percentage: number,
): Promise<{ id: string }> {
  // A start receipt needs an RKSV category on every active tax rate (feature 012).
  const rksvCategory = percentage === 20 ? "normal" : percentage === 10 ? "reduced1" : undefined;
  const response = await request.post("/api/tax-rates", {
    headers,
    data: { percentage, ...(rksvCategory ? { rksvCategory } : {}) },
  });
  if (response.status() === 201) return (await response.json()) as { id: string };
  expect(response.status(), "/api/tax-rates").toBe(409);
  const rates = (await (await request.get("/api/tax-rates", { headers })).json()) as {
    id: string;
    percentage: number;
  }[];
  const existing = rates.find((rate) => Number(rate.percentage) === percentage);
  if (!existing) throw new Error(`tax rate ${percentage} exists but is not listed`);
  return existing;
}

/** A proceeds account number 4000–4999 that nothing uses yet; a clash draws again (see `support/accounts.ts`). */
async function proceedsAccount(
  request: APIRequestContext,
  headers: Record<string, string>,
  taxRateId: string,
  name: string,
): Promise<string> {
  for (let attempt = 0; attempt < 20; attempt++) {
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber: await freeAccountNumber(request, headers), name, taxRateId },
    });
    if (response.status() === 201) return ((await response.json()) as { id: string }).id;
    expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  throw new Error("no free proceeds account number");
}

/** An asset account 2000–2999 (no tax rate; the Kassa account of a register). */
async function assetAccount(
  request: APIRequestContext,
  headers: Record<string, string>,
  name: string,
): Promise<string> {
  const taken = new Set(
    (
      (await (await request.get("/api/proceeds-accounts", { headers })).json()) as {
        accountNumber: number;
      }[]
    ).map((account) => account.accountNumber),
  );
  const free: number[] = [];
  for (let number = 2000; number <= 2999; number++) if (!taken.has(number)) free.push(number);
  for (let attempt = 0; attempt < 20 && free.length > 0; attempt++) {
    const index = Math.floor(Math.random() * free.length);
    const [accountNumber] = free.splice(index, 1);
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber, name },
    });
    if (response.status() === 201) return ((await response.json()) as { id: string }).id;
    expect(response.status(), "/api/proceeds-accounts (asset)").toBe(409);
  }
  throw new Error("no free asset account number");
}

/** The fixed id of the built-in category "Kommissionsware" (feature 017). */
export const commissionCategoryId = "00000000-0000-7000-8000-000000000101";

// The three commission helpers below go through the API like the rest of the set-up. The app accepts these requests from
// the later phases of feature 017 on (Verrechnungskonto: T027, subcategory: T028, article without prices: US1).

/** A Verrechnungskonto 3000–3999 (no tax rate); a clash draws again. */
export async function clearingAccount(
  request: APIRequestContext,
  headers: Record<string, string>,
  name: string,
): Promise<string> {
  const taken = new Set(
    (
      (await (await request.get("/api/proceeds-accounts", { headers })).json()) as {
        accountNumber: number;
      }[]
    ).map((account) => account.accountNumber),
  );
  const free: number[] = [];
  for (let number = 3000; number <= 3999; number++) if (!taken.has(number)) free.push(number);
  for (let attempt = 0; attempt < 20 && free.length > 0; attempt++) {
    const [accountNumber] = free.splice(Math.floor(Math.random() * free.length), 1);
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber, name },
    });
    if (response.status() === 201) return ((await response.json()) as { id: string }).id;
    expect(response.status(), "/api/proceeds-accounts (clearing)").toBe(409);
  }
  throw new Error("no free clearing account number");
}

/** A subcategory of "Kommissionsware" on a proceeds account or Verrechnungskonto; returns its id. */
export async function commissionCategory(
  request: APIRequestContext,
  headers: Record<string, string>,
  proceedsAccountId: string,
  name: string,
): Promise<string> {
  const category = await create<{ id: string }>(request, headers, "/api/categories", {
    name,
    proceedsAccountId,
    parentId: commissionCategoryId,
  });
  return category.id;
}

/** A commission article; a price of `null` stays empty ("freier Preis" for the selling price). */
export async function commissionArticle(
  request: APIRequestContext,
  headers: Record<string, string>,
  article: {
    name: string;
    vendorId: string;
    categoryId: string;
    sellingPrice: number | null;
    buyingPrice?: number | null;
    ean?: string;
  },
): Promise<string> {
  const { ean, buyingPrice = null, ...data } = article;
  const created = await create<{ id: string }>(request, headers, "/api/articles", {
    ...data,
    buyingPrice,
    eans: ean ? [ean] : [],
    generateCustomEan: false,
  });
  return created.id;
}

/**
 * Seeds what a sales scenario needs: a 20 % and a 10 % tax rate, a proceeds account and a category, an asset account,
 * an active stock location, a register on it, a vendor and two active articles with EANs.
 */
export async function seedPosData(request: APIRequestContext, tag: string): Promise<PosSeed> {
  const headers = await adminHeaders(request);
  const rate = await taxRate(request, headers, 20);
  const reduced = await taxRate(request, headers, 10);
  const proceedsAccountId = await proceedsAccount(request, headers, rate.id, `E2E Kassa ${tag}`);
  const reducedAccountId = await proceedsAccount(
    request,
    headers,
    reduced.id,
    `E2E Kassa ermäßigt ${tag}`,
  );
  const assetAccountId = await assetAccount(request, headers, `E2E Kasse ${tag}`);
  const location = await create<{ id: string }>(request, headers, "/api/stock-locations", {
    name: `E2E Kassenlager ${tag}`,
  });
  const registerName = `E2E Kasse ${tag}`;
  const register = await create<{ id: string }>(request, headers, "/api/registers", {
    name: registerName,
    locationId: location.id,
    accountId: assetAccountId,
  });
  // Feature 012 (T058): the gate refuses an unfiscalized register, so the 010 and 013 journeys sell on one that is in operation.
  await putRegisterInOperation(request, register.id);
  const vendor = await create<{ id: string }>(request, headers, "/api/vendors", {
    name: `E2E Lieferant ${tag}`,
    calculationFactor: 2.5,
  });
  const category = await create<{ id: string }>(request, headers, "/api/categories", {
    name: `E2E Kerzen ${tag}`,
    proceedsAccountId,
  });

  // The tax rate of an article comes from the proceeds account of its category: the second article is in a 10 % category.
  const reducedCategory = await create<{ id: string }>(request, headers, "/api/categories", {
    name: `E2E Duftkerzen ${tag}`,
    proceedsAccountId: reducedAccountId,
  });

  const block = (parseInt(tag, 36) % 400000) * 10;
  const articles: PosSeed["articles"] = [];
  const specs = [
    { name: `Kerze ${tag} rot`, sellingPrice: 4.99, categoryId: category.id },
    { name: `Duftkerze ${tag} blau`, sellingPrice: 9.9, categoryId: reducedCategory.id },
  ];
  for (const [index, spec] of specs.entries()) {
    const ean = ean13(`4006${String(block + index).padStart(8, "0")}`);
    const article = await create<{ id: string }>(request, headers, "/api/articles", {
      name: spec.name,
      vendorId: vendor.id,
      categoryId: spec.categoryId,
      buyingPrice: 2.5,
      sellingPrice: spec.sellingPrice,
      eans: [ean],
      generateCustomEan: false,
    });
    articles.push({ id: article.id, name: spec.name, ean, sellingPrice: spec.sellingPrice });
  }

  return {
    headers,
    taxRateId: rate.id,
    proceedsAccountId,
    assetAccountId,
    locationId: location.id,
    registerId: register.id,
    registerName,
    categoryId: category.id,
    vendorId: vendor.id,
    articles,
  };
}

/** Every visible button, link and input of the page: a touch target of at least `other` px (`primary` for `data-touch="primary"`). */
export async function expectTouchTargets(page: Page, rules: TouchRules = posTouchRules) {
  const targets = await page
    .locator("button:visible, a[href]:visible, input:visible, select:visible, textarea:visible")
    .evaluateAll((elements) =>
      elements.map((element) => {
        const box = element.getBoundingClientRect();
        return {
          text: (element.textContent ?? element.getAttribute("aria-label") ?? "")
            .trim()
            .slice(0, 40),
          width: box.width,
          height: box.height,
          primary: element.getAttribute("data-touch") === "primary",
        };
      }),
    );
  for (const target of targets) {
    const minimum = target.primary ? rules.primary : rules.other;
    expect(target.width, `width of "${target.text}"`).toBeGreaterThanOrEqual(minimum - 0.5);
    expect(target.height, `height of "${target.text}"`).toBeGreaterThanOrEqual(minimum - 0.5);
  }
}

/** The page is not wider than the viewport: no horizontal scrolling on phones (16 px gutters are the layout's job). */
export async function expectNoHorizontalOverflow(page: Page) {
  const { overflow, offenders } = await page.evaluate(() => {
    const width = document.documentElement.clientWidth;
    // The innermost elements reaching past the right edge, so a failure names the culprit.
    const offenders = [...document.body.querySelectorAll<HTMLElement>("*")]
      .filter((element) => element.getBoundingClientRect().right > width + 0.5)
      .filter(
        (element) =>
          ![...element.children].some((child) => child.getBoundingClientRect().right > width + 0.5),
      )
      .slice(0, 5)
      .map((element) => {
        const name = `${element.tagName.toLowerCase()}${element.className ? `.${String(element.className).split(" ").join(".")}` : ""}`;
        return `${name} "${(element.textContent ?? "").trim().slice(0, 40)}" right=${Math.round(element.getBoundingClientRect().right)}`;
      });
    return { overflow: document.documentElement.scrollWidth - width, offenders };
  });
  expect(
    overflow,
    `horizontal overflow in px; widest: ${offenders.join("; ")}`,
  ).toBeLessThanOrEqual(0);
}

/**
 * Pairs a card terminal through the API (feature 013). The fake reader accepts a test code once: a code another test already
 * paired is refused with 409, and the next code from `nextCode` is tried. Returns the terminal's id and the code used.
 */
export async function pairCardTerminal(
  request: APIRequestContext,
  headers: Record<string, string>,
  name: string,
  nextCode: () => string,
): Promise<{ id: string; code: string }> {
  for (let attempt = 0; attempt < 50; attempt++) {
    const code = nextCode();
    const response = await request.post("/api/card-terminals", {
      headers,
      data: { name, pairingCode: code },
    });
    if (response.status() === 201) {
      return { id: ((await response.json()) as { id: string }).id, code };
    }
    expect(response.status(), "pair terminal").toBe(409);
  }
  throw new Error("no free test pairing code");
}

/** Runs axe on the page and fails on any violation. */
export async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  // A transition that is reversed or cancelled (a hover that ends under the opening dialog) rejects `finished`; only the settling matters.
  // Endless animations (the card terminal's spinner) never finish and do not change a colour's contrast: they are not waited for.
  await page.evaluate(async () => {
    const finite = () =>
      document.getAnimations().filter((a) => a.effect?.getComputedTiming().iterations !== Infinity);
    while (finite().length > 0) {
      await Promise.allSettled(finite().map((a) => a.finished));
    }
  });
  const results = await new AxeBuilder({ page }).analyze();
  expect(results.violations).toEqual([]);
}
