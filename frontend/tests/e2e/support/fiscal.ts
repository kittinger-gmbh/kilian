import { expect, type APIRequestContext, type Locator } from "@playwright/test";

import { t } from "../../../src/i18n/de";
import { chooseSearchable } from "../searchableSelect";
import { adminHeaders } from "./accounts";

/**
 * The RKSV category of a tax rate in its add dialog: required once a register is in operation (feature 012). The master-data
 * specs choose "Besonders (E)" for every rate they add.
 */
export async function chooseRksvCategory(dialog: Locator): Promise<void> {
  await chooseSearchable(
    dialog.getByRole("combobox", { name: t("taxRates.form.rksvCategory") }),
    t("taxRates.rksv.E"),
  );
}

// Puts a register into operation for the 010 and 013 journeys (feature 012, T058): the gate refuses every transaction of an
// unfiscalized register. Set-up only, as Admin, through the API and the test endpoints; safe to call from parallel specs
// (the SCU step, the company data and the shared receipt printer are shared and created once). The signing runs against the
// fake fiskaltrust cloud cashbox (`PUT /api/test/fiscal-cloud`, `FakeFiscalCloud`, Kassen-ID `KILIAN-TEST-1`), which is in
// `ok` mode outside the `@printer-state` tests.

export const SHARED_RECEIPT_PRINTER_NAME = "E2E Bondrucker";

function base64(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes));
}

/** How the fake fiskaltrust cloud cashbox answers (`PUT /api/test/fiscal-cloud`, body `{ mode }`). */
export type FiscalCloudMode = "ok" | "deviceFailed" | "unreachable" | "credentialsRejected";

/**
 * Switches the fake fiskaltrust cloud cashbox (one state per app instance). Only the `@printer-state` tests switch it, and
 * they run alone and restore `ok` afterwards. The E2E host has no other cloud: every signing goes through it.
 */
export async function setFiscalCloud(
  request: APIRequestContext,
  headers: Record<string, string>,
  mode: FiscalCloudMode,
): Promise<void> {
  const response = await request.put("/api/test/fiscal-cloud", { headers, data: { mode } });
  expect(response.status(), "PUT /api/test/fiscal-cloud").toBe(200);
}

/**
 * Runs one echo to the fake cloud now and returns when it did (`GET /api/fiscal/connection?refresh=true`). The stored status is
 * checked at most once a minute (FR-048), so after a switch the status page shows the old answer until an echo ran. Waits
 * (5 s steps, up to 80 s) for the minute to pass. Tagged tests only: they run alone, so no other spec echoes meanwhile.
 */
export async function checkFiscalConnectionNow(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<void> {
  for (let attempt = 0; attempt < 17; attempt++) {
    const answer = await request.get("/api/fiscal/connection?refresh=true", { headers });
    expect(answer.status(), "GET /api/fiscal/connection").toBe(200);
    if (((await answer.json()) as { refreshed: boolean }).refreshed) return;
    await new Promise((resolve) => setTimeout(resolve, 5_000));
  }
  throw new Error("the fiskaltrust status was not checked within 80 seconds");
}

/**
 * The company data complete (name, street, postal code, town): saved once through the API when the record is still
 * incomplete. The start receipt needs them; the record is shared by the whole database (see fiscal-us4).
 */
export async function ensureCompanyProfile(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<void> {
  const current = await request.get("/api/company-profile", { headers });
  expect(current.status()).toBe(200);
  if (((await current.json()) as { complete: boolean }).complete) return;
  const etag = current.headers()["etag"];
  const saved = await request.put("/api/company-profile", {
    headers: etag ? { ...headers, "If-Match": etag } : { ...headers, "If-None-Match": "*" },
    data: {
      name: "Kilian Testbetrieb",
      street: "Teststraße 1",
      postalCode: "1010",
      town: "Wien",
      country: "Österreich",
    },
  });
  // A parallel worker may have saved first (412): then the record is complete.
  expect([200, 412]).toContain(saved.status());
}

/**
 * Every active tax rate has an RKSV category (the start receipt is refused with `missingRksvCategory` otherwise, and the
 * rates are shared by the whole database). The rates the master-data specs create with arbitrary percentages get "special"
 * (Sonderstufe), the others keep theirs. Set-up only.
 */
export async function ensureRksvCategories(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<void> {
  const rates = (await (await request.get("/api/tax-rates", { headers })).json()) as {
    id: string;
    isActive: boolean;
    rksvCategory: string | null;
  }[];
  for (const rate of rates) {
    if (!rate.isActive || rate.rksvCategory) continue;
    const current = await request.get(`/api/tax-rates/${rate.id}`, { headers });
    const put = await request.put(`/api/tax-rates/${rate.id}/rksv-category`, {
      headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
      data: { rksvCategory: "special" },
    });
    // 412: a parallel worker changed the rate first; it then has its category or is refused by the next call.
    expect([200, 204, 412], `rksv category of tax rate ${rate.id}`).toContain(put.status());
  }
}

/** The shared receipt printer: created and certified once, connected and ready. Returns its id. */
export async function ensureReceiptPrinter(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<string> {
  // The list item of an Admin carries `certificateNotAfter` once a certificate exists (PrinterResponse.CertificateNotAfter).
  const list = async () =>
    (await (await request.get("/api/printers", { headers })).json()) as {
      id: string;
      name: string;
      certificateNotAfter?: string | null;
    }[];
  let printer = (await list()).find((row) => row.name === SHARED_RECEIPT_PRINTER_NAME);
  if (!printer) {
    const created = await request.post("/api/printers", {
      headers,
      data: { name: SHARED_RECEIPT_PRINTER_NAME, model: "TSP143" },
    });
    if (created.status() === 201) {
      const id = ((await created.json()) as { id: string }).id;
      const der = await request.post(`/api/test/printers/${id}/certificate`, { headers });
      expect(der.status(), "printer certificate").toBe(200);
      const current = await request.get(`/api/printers/${id}`, { headers });
      const put = await request.put(`/api/printers/${id}/certificate`, {
        headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
        data: { certificate: base64(new Uint8Array(await der.body())) },
      });
      expect(put.status(), "printer certificate upload").toBe(200);
      printer = { id, name: SHARED_RECEIPT_PRINTER_NAME };
    } else {
      expect(created.status(), "/api/printers").toBe(409);
    }
  }
  for (let attempt = 0; attempt < 60; attempt++) {
    printer = (await list()).find((row) => row.name === SHARED_RECEIPT_PRINTER_NAME);
    if (printer?.certificateNotAfter) break;
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  if (!printer?.certificateNotAfter)
    throw new Error("the shared receipt printer has no certificate");
  const fake = await request.post(`/api/test/printers/${printer.id}/fake`, {
    headers,
    data: { connected: true, status: "ready" },
  });
  expect(fake.status()).toBe(204);
  return printer.id;
}

/**
 * Chooses the shared receipt printer, connects the register to a new queue, stamps the SCU step and creates the start receipt.
 * The register must not be in operation yet; the Kassen-ID and the signature come from the fake fiskaltrust cloud.
 */
export async function putRegisterInOperation(
  request: APIRequestContext,
  registerId: string,
): Promise<void> {
  const headers = await adminHeaders(request);
  // The fake cloud signs (a tagged test that switched it restores `ok`; this makes the set-up independent of the order).
  await setFiscalCloud(request, headers, "ok");
  // The start receipt is refused (409 companyProfileIncomplete) until the company data are complete (fresh databases), and
  // while an active tax rate has no RKSV category (missingRksvCategory).
  await ensureCompanyProfile(request, headers);
  await ensureRksvCategories(request, headers);
  const printerId = await ensureReceiptPrinter(request, headers);

  const register = await request.get(`/api/registers/${registerId}`, { headers });
  expect(register.status()).toBe(200);
  const body = (await register.json()) as {
    name: string;
    location: { id: string };
    account: { id: string };
  };
  const chosen = await request.put(`/api/registers/${registerId}`, {
    headers: { ...headers, "If-Match": register.headers()["etag"] ?? "" },
    data: {
      name: body.name,
      locationId: body.location.id,
      accountId: body.account.id,
      receiptPrinterId: printerId,
    },
  });
  expect(chosen.status(), "register receipt printer").toBe(200);

  const queue = await request.put(`/api/registers/${registerId}/fiscal/queue`, {
    headers: { ...headers, "If-Match": chosen.headers()["etag"] ?? "" },
    data: { queueId: crypto.randomUUID() },
  });
  expect(queue.status(), "register queue").toBe(200);
  const scu = await request.put("/api/fiscal/settings/scu-registered", { headers });
  expect(scu.status(), "scu step").toBe(200);
  const start = await request.post(`/api/registers/${registerId}/special-receipts`, {
    headers,
    data: { id: crypto.randomUUID(), kind: "start" },
  });
  expect(start.status(), `start receipt: ${await start.text()}`).toBe(201);
}
