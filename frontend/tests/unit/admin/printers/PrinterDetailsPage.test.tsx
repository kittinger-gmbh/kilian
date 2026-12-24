import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt, text } from "../../detailsTestUtils";

// Contract: specs/011-printer-selection/contracts/ui-routes.md "Admin details page", "Certificate upload dialog".
//   - /admin/drucker/:id (printers.manage): header with name, badges and "Umbenennen"; groups Status (status text,
//     "Zuletzt gemeldet", refused-attempt warning) and Einrichtung (steps, install command with "Kopieren", certificate
//     line, "Zertifikat hochladen" or "Zugang erneuern").
//   - Upload: PUT /api/printers/{id}/certificate with If-Match and {certificate: "<base64>"}; refusals show one text each.

const details = {
  id: "p1",
  name: "Laden",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: "2026-03-02T11:15:30",
  available: true,
  certificateNotAfter: "2028-03-02T11:00:00",
  queue: [],
  queueMore: 0,
  setup: {
    printerId: "p1",
    tenantId: "t",
    connectorClientId: "c",
    kilianScope: "s",
    kilianBaseUrl: "https://kilian.example",
    installCommand: '.\\install.ps1 -PrinterId 6f1c2e3a -PrinterQueue "LW450"',
  },
  certificate: {
    thumbprint: "1A2B3C4D5E6F",
    notAfter: "2028-03-02T11:00:00",
    uploadedAt: "2026-03-02T10:00:00",
  },
  refusedAttemptAt: null,
};

const withoutCertificate = {
  ...details,
  setup: details.setup,
  certificate: null,
  certificateNotAfter: null,
};

const fetchMock = vi.fn();
type Handler = (method: string, path: string, init?: RequestInit) => Response | Promise<Response>;
let handler: Handler = () => new Response(null, { status: 500 });

function serve(next: Handler) {
  handler = next;
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost");
    return Promise.resolve(handler(init?.method ?? "GET", url.pathname, init));
  });
}

const sent = (method: string) => fetchMock.mock.calls.filter(([, init]) => init?.method === method);

function chooseFile(name = "kilian-printer-6f1c2e3a.cer") {
  const input = document.querySelector<HTMLInputElement>('input[type="file"]')!;
  const file = new File([new Uint8Array([1, 2, 3])], name, { type: "application/pkix-cert" });
  return userEvent.upload(input, file);
}

describe("Drucker details (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, details, { ETag: '"1"' });
      return new Response(null, { status: 404 });
    });
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the status, queue, set-up and history groups", async () => {
    renderAt("/admin/drucker/p1");

    expect(await screen.findByRole("heading", { level: 1, name: /Laden/ })).toBeTruthy();
    expect(screen.getAllByText("Bereit").length).toBeGreaterThan(0);
    expect(screen.getByText("Standarddrucker")).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Status" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Warteschlange" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Einrichtung" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Verlauf" })).toBeTruthy();
    expect(text(document.body)).toContain("Zuletzt gemeldet: 02.03.2026 11:15:30");
    await waitFor(() => expect(document.title).toBe("Laden – KILIAN"));
  });

  it("shows the install command in a box and copies it with a status message", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(screen.getByText(details.setup.installCommand)).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Kopieren" }));

    expect(writeText).toHaveBeenCalledWith(details.setup.installCommand);
    expect(await screen.findByText("Befehl kopiert.")).toBeTruthy();
  });

  it("shows the certificate line and offers renewal when one is stored", async () => {
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(text(document.body)).toContain("Zertifikat 1A2B3C4D … gültig bis 02.03.2028");
    expect(screen.getByRole("button", { name: "Zugang erneuern" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Zertifikat hochladen" })).toBeNull();
  });

  it("says that no certificate is stored and offers the upload", async () => {
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(200, withoutCertificate, { ETag: '"1"' })
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker/p1");

    expect(await screen.findByText("Kein Zertifikat hinterlegt.")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Zertifikat hochladen" })).toBeTruthy();
  });

  it("shows the refused-attempt warning with date and time", async () => {
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(200, { ...details, refusedAttemptAt: "2026-03-03T09:05:00" }, { ETag: '"1"' })
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(text(document.body)).toContain(
      "Am 03.03.2026 um 09:05 hat sich eine Installation mit einem nicht hinterlegten Zertifikat angemeldet.",
    );
  });

  it("renames with the model disabled and sends If-Match", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, details, { ETag: '"1"' });
      if (method === "PUT" && path === "/api/printers/p1")
        return json(200, { ...details, name: "Theke" }, { ETag: '"2"' });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    await userEvent.click(screen.getByRole("button", { name: "Umbenennen" }));
    const dialog = await screen.findByRole("dialog", { name: "Drucker umbenennen" });
    expect(
      within(dialog)
        .getByRole("combobox", { name: /Modell/ })
        .getAttribute("aria-disabled"),
    ).toBe("true");
    expect(within(dialog).getByText("Das Modell kann nicht geändert werden.")).toBeTruthy();
    const name = within(dialog).getByRole("textbox", { name: "Name" });
    await userEvent.clear(name);
    await userEvent.type(name, "Theke");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(await screen.findByText("Drucker „Theke“ umbenannt.")).toBeTruthy();
    expect(sent("PUT")[0]![1]!.headers).toMatchObject({ "If-Match": '"1"' });
  });

  it("uploads the certificate as base64 with If-Match and confirms", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, withoutCertificate, { ETag: '"1"' });
      if (method === "PUT" && path === "/api/printers/p1/certificate")
        return json(200, details, { ETag: '"2"' });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Zertifikat hochladen" }));
    const dialog = await screen.findByRole("dialog", { name: "Zertifikat hochladen" });
    await chooseFile();
    await userEvent.click(within(dialog).getByRole("button", { name: "Hochladen" }));

    expect(await screen.findByText("Zertifikat für „Laden“ hochgeladen.")).toBeTruthy();
    const put = sent("PUT")[0]!;
    expect(put[1]!.headers).toMatchObject({ "If-Match": '"1"' });
    expect(JSON.parse(String(put[1]!.body))).toEqual({ certificate: "AQID" });
  });

  it("warns before a renewal replaces the certificate", async () => {
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Zugang erneuern" }));
    const dialog = await screen.findByRole("dialog", { name: "Zertifikat hochladen" });
    expect(
      within(dialog).getByText("Die bisherige Installation kann danach nicht mehr drucken."),
    ).toBeTruthy();
  });

  it.each([
    ["certificateInvalid", "Die Datei ist kein gültiges Zertifikat."],
    ["certificateExpired", "Das Zertifikat ist abgelaufen oder noch nicht gültig."],
    ["certificateWrongPrinter", "Dieses Zertifikat gehört zu einem anderen Drucker."],
    ["certificateTooLong", "Das Zertifikat ist länger als 3 Jahre gültig."],
    ["certificateInUse", "Dieses Zertifikat ist bereits bei einem anderen Drucker hinterlegt."],
  ])("names the refusal %s in the dialog and keeps it open", async (code, message) => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, withoutCertificate, { ETag: '"1"' });
      if (method === "PUT")
        return json(400, { status: 400, traceId: "t", errors: { certificate: [code] } });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Zertifikat hochladen" }));
    const dialog = await screen.findByRole("dialog", { name: "Zertifikat hochladen" });
    await chooseFile();
    await userEvent.click(within(dialog).getByRole("button", { name: "Hochladen" }));

    expect(await within(dialog).findByText(message)).toBeTruthy();
    expect(dialog.hasAttribute("open")).toBe(true);
    expect(within(dialog).getByLabelText("Zertifikatsdatei (.cer)")).toBeTruthy();
  });

  it("names the identity provider outage with the 503 text", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, withoutCertificate, { ETag: '"1"' });
      if (method === "PUT") return json(503, { status: 503, traceId: "t" });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Zertifikat hochladen" }));
    const dialog = await screen.findByRole("dialog", { name: "Zertifikat hochladen" });
    await chooseFile();
    await userEvent.click(within(dialog).getByRole("button", { name: "Hochladen" }));

    await waitFor(() =>
      expect(
        within(dialog).getByText(
          "Der Zugang konnte nicht in Entra eingetragen werden. Bitte später erneut versuchen.",
        ),
      ).toBeTruthy(),
    );
  });

  it("has no accessibility violations", async () => {
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });
    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});

// Contract: ui-routes.md "Print actions (changed)" and "Admin details page": "Als Standard festlegen" only for a printer
// that is not the default; the confirm names the printer; PUT /api/printers/{id}/default with If-Match.
describe("Als Standard festlegen (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers the action only for a printer that is not the default", async () => {
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(200, details, { ETag: '"1"' })
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(screen.queryByRole("button", { name: "Als Standard festlegen" })).toBeNull();
  });

  it("confirms, then sends If-Match and reports the new default", async () => {
    const notDefault = { ...details, isDefault: false, name: "Lager Keller" };
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, notDefault, { ETag: '"1"' });
      if (method === "PUT" && path === "/api/printers/p1/default")
        return json(200, { ...notDefault, isDefault: true }, { ETag: '"2"' });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Als Standard festlegen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Standarddrucker festlegen?" });
    expect(
      within(dialog).getByText(
        "„Lager Keller“ wird Standarddrucker. Schnelldrucke gehen ab sofort an diesen Drucker.",
      ),
    ).toBeTruthy();
    expect(sent("PUT")).toHaveLength(0);

    await userEvent.click(within(dialog).getByRole("button", { name: "Festlegen" }));

    expect(await screen.findByText("„Lager Keller“ ist jetzt Standarddrucker.")).toBeTruthy();
    expect(sent("PUT")[0]![0]).toBe("/api/printers/p1/default");
    expect(sent("PUT")[0]![1]!.headers).toMatchObject({ "If-Match": '"1"' });
  });

  it("shows the conflict text when the printer changed since it was read", async () => {
    const notDefault = { ...details, isDefault: false };
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, notDefault, { ETag: '"1"' });
      if (method === "PUT" && path === "/api/printers/p1/default")
        return json(412, { status: 412, traceId: "t" });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Als Standard festlegen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Standarddrucker festlegen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Festlegen" }));

    expect(
      await screen.findByText(
        "Dieser Drucker wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
      ),
    ).toBeTruthy();
  });
});

// Contract: ui-routes.md "Admin details page" (T069): actions with their confirms and rules, the refused-attempt and expiry
// warnings, and the history lines (history group, `GET /api/printers/{id}/history`).
const DAY = 24 * 60 * 60 * 1000;
const keller = {
  id: "p2",
  name: "Lager Keller",
  model: "LW450",
  type: "label",
  isDefault: false,
  status: "notConnected",
  statusMessage: null,
  statusReportedAt: null,
  available: false,
  certificateNotAfter: null,
  queue: [],
  queueMore: 0,
  setup: { ...details.setup, printerId: "p2" },
  certificate: null,
  refusedAttemptAt: null,
};
/** The list rows (`PrinterResponse`) of printers shaped as details. */
type Row = {
  id: string;
  name: string;
  model: string;
  type: string;
  isDefault: boolean;
  status: string;
  statusMessage: string | null;
  statusReportedAt: string | null;
  available: boolean;
  certificateNotAfter: string | null;
};
const listing = (...printers: Row[]) =>
  printers.map((p) => ({
    id: p.id,
    name: p.name,
    model: p.model,
    type: p.type,
    isDefault: p.isDefault,
    status: p.status,
    statusMessage: p.statusMessage,
    statusReportedAt: p.statusReportedAt,
    available: p.available,
    certificateNotAfter: p.certificateNotAfter,
  }));

describe("Zugang, Löschen und Verlauf (admin, US4)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("withdraws the access after the confirm with If-Match and shows Noch nicht eingerichtet", async () => {
    let current: unknown = details;
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, current, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(details));
      if (method === "DELETE" && path === "/api/printers/p1/certificate") {
        current = { ...withoutCertificate, status: "notSetUp", statusMessage: null };
        return json(200, current, { ETag: '"2"' });
      }
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await userEvent.click(await screen.findByRole("button", { name: "Zugang entziehen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Zugang entziehen?" });
    expect(
      within(dialog).getByText("Die Installation kann danach nicht mehr drucken."),
    ).toBeTruthy();
    await userEvent.click(within(dialog).getByRole("button", { name: "Entziehen" }));

    expect(await screen.findByText("Zugang zu „Laden“ entzogen.")).toBeTruthy();
    expect((await screen.findAllByText("Noch nicht eingerichtet")).length).toBeGreaterThan(0);
    expect(sent("DELETE")[0]![1]!.headers).toMatchObject({ "If-Match": '"1"' });
  });

  it("keeps Löschen disabled for the default printer while other label printers exist", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, details, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(details, keller));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    await waitFor(() =>
      expect((screen.getByRole("button", { name: "Löschen" }) as HTMLButtonElement).disabled).toBe(
        true,
      ),
    );
    expect(screen.getByText("Zuerst einen anderen Drucker als Standard festlegen.")).toBeTruthy();
  });

  it("warns that no label can be printed when the last label printer is deleted", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, details, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(details));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });
    await waitFor(() =>
      expect((screen.getByRole("button", { name: "Löschen" }) as HTMLButtonElement).disabled).toBe(
        false,
      ),
    );

    await userEvent.click(screen.getByRole("button", { name: "Löschen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Drucker löschen?" });
    expect(text(dialog)).toContain("„Laden“ wird gelöscht.");
    expect(text(dialog)).toContain("Danach können keine Etiketten gedruckt werden.");
  });

  it("deletes a printer with If-Match and returns to the list with the result", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p2")
        return json(200, keller, { ETag: '"4"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(details));
      if (method === "DELETE" && path === "/api/printers/p2")
        return new Response(null, { status: 204 });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p2");
    await screen.findByRole("heading", { level: 1, name: /Lager Keller/ });
    await userEvent.click(screen.getByRole("button", { name: "Löschen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Drucker löschen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Löschen" }));

    expect(await screen.findByText("Drucker „Lager Keller“ gelöscht.")).toBeTruthy();
    expect(sent("DELETE")[0]![1]!.headers).toMatchObject({ "If-Match": '"4"' });
  });

  it("warns from 30 days before the certificate expires", async () => {
    const soon = new Date(Date.now() + 10 * DAY).toISOString();
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(
            200,
            {
              ...details,
              certificateNotAfter: soon,
              certificate: { ...details.certificate, notAfter: soon },
            },
            { ETag: '"1"' },
          )
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(text(document.body)).toMatch(/Zertifikat läuft am \d{2}\.\d{2}\.\d{4} ab\./);
  });

  it("says that an expired certificate is expired", async () => {
    const past = new Date(Date.now() - DAY).toISOString();
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(
            200,
            {
              ...details,
              certificateNotAfter: past,
              certificate: { ...details.certificate, notAfter: past },
            },
            { ETag: '"1"' },
          )
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(await screen.findByText("Zertifikat ist abgelaufen.")).toBeTruthy();
  });

  it("does not warn while the certificate is valid for longer than 30 days", async () => {
    serve((method, path) =>
      method === "GET" && path === "/api/printers/p1"
        ? json(200, details, { ETag: '"1"' })
        : new Response(null, { status: 404 }),
    );
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(text(document.body)).not.toContain("Zertifikat läuft am");
    expect(text(document.body)).not.toContain("Zertifikat ist abgelaufen.");
  });

  it("shows the history lines of the printer", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, details, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(details));
      if (method === "GET" && path === "/api/printers/p1/history")
        return json(200, [
          {
            id: 4,
            event: "Changed",
            occurredAt: "2026-03-06T10:00:00",
            by: "Erika Muster",
            changes: [{ field: "certificate", old: "2028-03-02T11:00:00", new: null }],
          },
          {
            id: 3,
            event: "Changed",
            occurredAt: "2026-03-05T10:00:00",
            by: "Erika Muster",
            changes: [{ field: "certificate", old: null, new: "2028-03-02T11:00:00" }],
          },
          {
            id: 2,
            event: "Changed",
            occurredAt: "2026-03-04T10:00:00",
            by: "Erika Muster",
            changes: [
              { field: "isDefault", old: false, new: true },
              { field: "name", old: "Alt", new: "Laden" },
            ],
          },
          {
            id: 1,
            event: "Created",
            occurredAt: "2026-03-01T10:00:00",
            by: "Erika Muster",
            changes: [{ field: "name", old: null, new: "Alt" }],
          },
        ]);
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");

    expect(await screen.findByText("Angelegt", { exact: false })).toBeTruthy();
    expect(await screen.findByText("Umbenannt: Alt → Laden")).toBeTruthy();
    expect(screen.getByText("Als Standarddrucker festgelegt")).toBeTruthy();
    expect(screen.getByText("Zugang erneuert (gültig bis 02.03.2028)")).toBeTruthy();
    expect(screen.getByText("Zugang entzogen")).toBeTruthy();
  });
});

// Contract: ui-routes.md "Drucker (feature 011, changed)" (feature 012): a Bondrucker has no default mark and no "Als
// Standard festlegen"; its status reads "Kein Papier"; the group "Verwendet von" lists the registers that chose it as links
// to their master data; the install command includes "-Model TSP143"; deleting it while a register uses it is refused.
describe("Bondrucker details (admin, feature 012)", () => {
  const receipt = {
    id: "p3",
    name: "Bondrucker Theke",
    model: "TSP143",
    type: "receipt",
    isDefault: false,
    status: "noLabels",
    statusMessage: null,
    statusReportedAt: "2026-03-02T11:15:30",
    available: true,
    certificateNotAfter: "2028-03-02T11:00:00",
    queue: [],
    queueMore: 0,
    setup: {
      ...details.setup,
      printerId: "p3",
      installCommand:
        '.\\install.ps1 -PrinterId 6f1c2e3a -PrinterName "Star TSP143 (Theke)" -Model TSP143',
    },
    certificate: details.certificate,
    refusedAttemptAt: null,
    usedBy: [
      { id: "r1", name: "Kassa 1" },
      { id: "r2", name: "Kassa 2" },
    ],
  };

  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows no default mark, no set-as-default action and the status Kein Papier", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p3")
        return json(200, receipt, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(receipt));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p3");

    expect(await screen.findByRole("heading", { level: 1, name: /Bondrucker Theke/ })).toBeTruthy();
    expect(screen.getAllByText("Kein Papier").length).toBeGreaterThan(0);
    expect(screen.queryByText("Standarddrucker")).toBeNull();
    expect(screen.queryByRole("button", { name: "Als Standard festlegen" })).toBeNull();
  });

  it("shows the install command with the model TSP143", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p3")
        return json(200, receipt, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(receipt));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p3");
    await screen.findByRole("heading", { level: 1, name: /Bondrucker Theke/ });

    expect(screen.getByText(receipt.setup.installCommand)).toBeTruthy();
    expect(receipt.setup.installCommand).toContain("-Model TSP143");
  });

  it("lists the registers that use it under Verwendet von, as links to their master data", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p3")
        return json(200, receipt, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(receipt));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p3");
    await screen.findByRole("heading", { level: 1, name: /Bondrucker Theke/ });

    expect(screen.getByRole("heading", { level: 2, name: "Verwendet von" })).toBeTruthy();
    expect(screen.getByRole("link", { name: "Kassa 1" }).getAttribute("href")).toBe(
      "/admin/kassen/r1",
    );
    expect(screen.getByRole("link", { name: "Kassa 2" }).getAttribute("href")).toBe(
      "/admin/kassen/r2",
    );
  });

  it("says that no register uses it when the group is empty", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p3")
        return json(200, { ...receipt, usedBy: [] }, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(receipt));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p3");
    await screen.findByRole("heading", { level: 1, name: /Bondrucker Theke/ });

    expect(screen.getByText("Keiner Kassa zugeordnet.")).toBeTruthy();
  });

  it("has no Verwendet von group for a label printer", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p1")
        return json(200, details, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(details));
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p1");
    await screen.findByRole("heading", { level: 1, name: /Laden/ });

    expect(screen.queryByRole("heading", { name: "Verwendet von" })).toBeNull();
  });

  it("names the registers that use it when the deletion is refused", async () => {
    serve((method, path) => {
      if (method === "GET" && path === "/api/printers/p3")
        return json(200, receipt, { ETag: '"1"' });
      if (method === "GET" && path === "/api/printers") return json(200, listing(receipt));
      if (method === "DELETE" && path === "/api/printers/p3")
        return json(409, {
          status: 409,
          traceId: "t",
          code: "usedByRegisters",
          names: ["Kassa 1", "Kassa 2"],
        });
      return new Response(null, { status: 404 });
    });
    renderAt("/admin/drucker/p3");
    await screen.findByRole("heading", { level: 1, name: /Bondrucker Theke/ });
    await userEvent.click(screen.getByRole("button", { name: "Löschen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Drucker löschen?" });
    await userEvent.click(within(dialog).getByRole("button", { name: "Löschen" }));

    expect(
      await screen.findByText(
        /Der Drucker ist Bondrucker der Kassen .*Kassa 1.*Kassa 2.*Bitte zuerst bei diesen Kassen einen anderen Bondrucker wählen\./,
      ),
    ).toBeTruthy();
    expect(sent("DELETE")).toHaveLength(1);
  });
});
