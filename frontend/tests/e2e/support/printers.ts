import { expect, type APIRequestContext } from "@playwright/test";

import { adminHeaders } from "./accounts";

// The shared default label printer of the E2E app instance (feature 011). The label specs print through the default
// printer and read its recorded labels (`GET /api/test/label-jobs`), so every spec that prints needs one connected,
// ready default. The printer is created once per app instance and reused: a parallel spec may create it at the same
// time, so a 409 (duplicate name) means "wait until its certificate is there". Its certificate is uploaded once, by the
// creating request only: a second upload would replace the key the fake connector signs with.
export const SHARED_PRINTER_NAME = "E2E Standarddrucker";

interface PrinterRow {
  id: string;
  name: string;
  isDefault: boolean;
}

/** Base64 of bytes (the certificate upload body is base64 of the `.cer` file). */
function base64(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes));
}

async function listPrinters(request: APIRequestContext, headers: Record<string, string>) {
  const response = await request.get("/api/printers", { headers });
  expect(response.status(), "/api/printers").toBe(200);
  return (await response.json()) as PrinterRow[];
}

/** Uploads the test certificate of a printer (the fake connector keeps the key for its assertions). */
async function uploadCertificate(
  request: APIRequestContext,
  headers: Record<string, string>,
  id: string,
) {
  const der = await request.post(`/api/test/printers/${id}/certificate`, { headers });
  expect(der.status(), "certificate").toBe(200);
  const current = await request.get(`/api/printers/${id}`, { headers });
  expect(current.status()).toBe(200);
  const put = await request.put(`/api/printers/${id}/certificate`, {
    headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
    data: { certificate: base64(new Uint8Array(await der.body())) },
  });
  expect(put.status(), "certificate upload").toBe(200);
}

async function hasCertificate(
  request: APIRequestContext,
  headers: Record<string, string>,
  id: string,
) {
  const response = await request.get(`/api/printers/${id}`, { headers });
  expect(response.status()).toBe(200);
  const body = (await response.json()) as { certificate?: unknown };
  return body.certificate !== null && body.certificate !== undefined;
}

/**
 * Makes sure the shared default printer exists, has a certificate, is connected and reports ready, and is the default.
 * Returns its id. Set-up only, as Admin, through the API; safe to call from parallel specs.
 */
export async function ensureSharedDefaultPrinter(request: APIRequestContext): Promise<string> {
  const headers = await adminHeaders(request);
  let printer = (await listPrinters(request, headers)).find(
    (row) => row.name === SHARED_PRINTER_NAME,
  );

  if (!printer) {
    const created = await request.post("/api/printers", {
      headers,
      data: { name: SHARED_PRINTER_NAME, model: "LW450" },
    });
    if (created.status() === 201) {
      // This request created the printer, so it is the only one that uploads its certificate.
      const body = (await created.json()) as { id: string };
      await uploadCertificate(request, headers, body.id);
      printer = { id: body.id, name: SHARED_PRINTER_NAME, isDefault: false };
    } else {
      // Another parallel spec created it first (409): wait until that one has uploaded the certificate.
      expect(created.status(), "/api/printers").toBe(409);
      for (let attempt = 0; attempt < 60 && !printer; attempt++) {
        printer = (await listPrinters(request, headers)).find(
          (row) => row.name === SHARED_PRINTER_NAME,
        );
        if (printer && (await hasCertificate(request, headers, printer.id))) break;
        printer = undefined;
        await new Promise((resolve) => setTimeout(resolve, 250));
      }
      if (!printer) throw new Error(`${SHARED_PRINTER_NAME} did not get a certificate`);
    }
  } else if (!(await hasCertificate(request, headers, printer.id))) {
    await uploadCertificate(request, headers, printer.id);
  }

  // Connected and ready: the fake answers ready (the status of an earlier spec may have been switched off).
  const fake = await request.post(`/api/test/printers/${printer.id}/fake`, {
    headers,
    data: { connected: true, status: "ready" },
  });
  expect(fake.status(), "fake").toBe(204);

  if (!printer.isDefault) {
    const current = await request.get(`/api/printers/${printer.id}`, { headers });
    const response = await request.put(`/api/printers/${printer.id}/default`, {
      headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
    });
    expect(response.status(), "default").toBe(200);
  }
  return printer.id;
}

/** Uploads a test certificate for a printer created by a spec (Admin, API): the printer can then be set up and connected. */
export async function uploadTestCertificate(request: APIRequestContext, id: string) {
  await uploadCertificate(request, await adminHeaders(request), id);
}
