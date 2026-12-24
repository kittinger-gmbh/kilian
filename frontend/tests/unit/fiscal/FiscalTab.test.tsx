import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { setViewport } from "../shellTestUtils";
import { admin, at, json, notFound, renderAt, text } from "../detailsTestUtils";
import type { CurrentUser } from "../../../src/session/sessionContext";

// Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Admin: Kassa › Fiskalisierung" (top, warnings,
// "Einrichtung" steps 1 to 5) and openapi.yaml (RegisterFiscal, FiscalSettings, QueueConnectionInput, Refusal codes).
//   - /admin/kassen/:id/fiskalisierung (fiscal.manage): status line in text, Kassen-ID with "Kopieren", open signatures,
//     one warning per code, the numbered guide with its actions.
//   - Connecting the queue sends If-Match with the register's ETag; every refusal code is one text at the field.
//   - "Startbeleg erstellen" is disabled with the reason, asks for confirmation, and the print is followed until
//     "Startbeleg {Nr} gedruckt." or the print error text (FR-010, research R23).
// Later stories (outages, yearly receipts, DEP export, Sonderbelege, retirement) are not covered here.

const id = "r1";
const queueId = "a1b2c3d4-0000-4000-8000-000000000001";

const register = {
  id,
  name: "Kassa 1",
  location: { id: "l1", name: "Laden", isActive: true },
  account: { id: "a1", accountNumber: 2700, name: "Kasse 2700", kind: "asset", isActive: true },
  isActive: true,
  balance: 0,
  dayStatus: "none",
  hasTransactions: false,
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(1, 9, 0), by: "Erika Muster" },
};

const emptySteps = {
  scuRegistered: null,
  fonRegistered: null,
  startReceiptChecked: null,
  fonDeregistered: null,
};

const base = {
  status: "notFiscalized",
  queueId: null,
  cashBoxIdentification: null,
  certificateSerial: null,
  receiptPrinter: { id: "p1", name: "Bondrucker", type: "receipt", status: "ready" },
  pendingCount: 0,
  startReceipt: null,
  steps: emptySteps,
  yearlyReceipts: [],
  outages: [],
  exports: [],
  warnings: [] as string[],
};

const connected = {
  ...base,
  status: "connected",
  queueId,
  cashBoxIdentification: "KASSA-0001",
};

const startReceipt = {
  transactionId: "t1",
  receiptNumber: "RK-1",
  recordedAt: at(2, 10, 0),
  checked: null,
};

const inOperationUnchecked = {
  ...connected,
  status: "inOperation",
  certificateSerial: "5A3F10",
  startReceipt,
  warnings: ["startReceiptUnchecked"],
};

const stamp = { at: at(2, 9, 30), by: "Max Beispiel" };

const settings = {
  scuRegistered: null as typeof stamp | null,
  certificateSerial: null,
};

// The read-only "fiskaltrust-Verbindung" status (FR-047, FR-048), checked when the tab opens.
const connection = {
  status: "connected",
  lastEchoAt: "2026-12-05T08:30:00Z",
  httpStatus: 200,
  refreshed: true,
};

const fetchMock = vi.fn();
let fiscal: unknown;
let settingsBody: unknown;
let handlerExtra: (method: string, path: string, init?: RequestInit) => Response | undefined;

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const path = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    const extra = handlerExtra(method, path, init);
    if (extra) return Promise.resolve(extra);
    if (method === "GET" && path === `/api/registers/${id}`) {
      return Promise.resolve(json(200, register, { ETag: '"4"' }));
    }
    if (method === "GET" && path === `/api/registers/${id}/fiscal`) {
      return Promise.resolve(json(200, fiscal));
    }
    if (method === "GET" && path === "/api/fiscal/settings") {
      return Promise.resolve(json(200, settingsBody));
    }
    if (method === "GET" && path === "/api/fiscal/connection") {
      return Promise.resolve(json(200, connection));
    }
    return Promise.resolve(notFound());
  });
}

const calls = (method: string, path: string) =>
  fetchMock.mock.calls.filter(
    ([input, init]) =>
      ((init as RequestInit | undefined)?.method ?? "GET") === method &&
      new URL(String(input), "http://localhost").pathname === path,
  );

const body = (call: unknown[]) => JSON.parse(String((call[1] as RequestInit).body));

async function open(state: unknown, user: CurrentUser = admin) {
  fiscal = state;
  renderAt(`/admin/kassen/${id}/fiskalisierung`, user);
  await screen.findByRole("heading", { level: 2, name: "Einrichtung" });
}

const step = (title: string) =>
  screen.getByRole("heading", { level: 3, name: title }).closest("li") as HTMLElement;

describe("Fiskalisierung tab (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    fiscal = base;
    settingsBody = settings;
    handlerExtra = () => undefined;
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the fiskaltrust status above the register's status line", async () => {
    await open(base);

    const status = await screen.findByText(/^fiskaltrust: Verbunden \(zuletzt geprüft /);
    const line = screen.getByTestId("fiscal-status");
    expect(status.compareDocumentPosition(line) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const asked = fetchMock.mock.calls.map(([input]) => {
      const url = new URL(String(input), "http://localhost");
      return url.pathname + url.search;
    });
    expect(asked).toContain("/api/fiscal/connection?refresh=true");
  });

  it("shows the title, the tabs with Fiskalisierung current and the guide steps", async () => {
    await open(base);

    expect(await screen.findByRole("heading", { level: 1, name: "Kassa 1" })).toBeTruthy();
    expect(document.title).toBe("Fiskalisierung Kassa 1 – KILIAN");
    expect(screen.getByRole("link", { name: "Fiskalisierung" }).getAttribute("aria-current")).toBe(
      "page",
    );
    expect(screen.getByRole("link", { name: "Stammdaten" }).getAttribute("href")).toBe(
      "/admin/kassen/r1",
    );
    for (const title of [
      "fiskaltrust-Queue verbinden",
      "Signaturerstellungseinheit in FinanzOnline registrieren",
      "Kassa in FinanzOnline registrieren",
      "Startbeleg erstellen",
      "Startbeleg mit der BMF-App prüfen",
    ]) {
      expect(screen.getByRole("heading", { level: 3, name: title })).toBeTruthy();
    }
    // Section "Betrieb" (Nullbeleg, Ausfälle) is part of T094; the retirement comes with its story.
    expect(screen.getByRole("heading", { level: 2, name: "Betrieb" })).toBeTruthy();
    expect(screen.queryByRole("heading", { name: "Außer Betrieb nehmen" })).toBeNull();
  });

  it.each([
    ["not fiscalized", base, "Nicht fiskalisiert"],
    ["connected", connected, "Verbunden – Startbeleg fehlt"],
    ["start receipt unchecked", inOperationUnchecked, "In Betrieb – Startbeleg prüfen"],
    [
      "in operation",
      { ...inOperationUnchecked, startReceipt: { ...startReceipt, checked: stamp }, warnings: [] },
      "In Betrieb",
    ],
    [
      "outage",
      {
        ...inOperationUnchecked,
        startReceipt: { ...startReceipt, checked: stamp },
        outages: [
          {
            id: "o1",
            kind: "deviceFailed",
            startedAt: at(2, 10, 0),
            affectedCount: 1,
          },
        ],
      },
      "Ausfall seit 02.03.2026 10:00",
    ],
    ["stopped", { ...inOperationUnchecked, status: "stopped" }, "Außer Betrieb (Schlussbeleg)"],
  ])("shows the status %s as text", async (_name, state, label) => {
    await open(state);

    const line = screen.getByTestId("fiscal-status");
    expect(text(line)).toBe(label);
    expect(line.querySelector("svg")).not.toBeNull();
  });

  it("shows the Kassen-ID with a copy action and the open signatures only when there are some", async () => {
    const user = userEvent.setup();
    await open({ ...connected, pendingCount: 3 });

    expect(screen.getByText("Offene Signaturen: 3")).toBeTruthy();
    const top = screen.getByTestId("fiscal-status").parentElement as HTMLElement;
    expect(text(top)).toContain("Kassen-ID: KASSA-0001");
    await user.click(within(top).getByRole("button", { name: "Kassen-ID kopieren" }));
    expect(await navigator.clipboard.readText()).toBe("KASSA-0001");
  });

  it("hides the open signatures at zero", async () => {
    await open(connected);

    expect(screen.queryByText(/Offene Signaturen/)).toBeNull();
  });

  it("lists one warning per code with the contract texts and links", async () => {
    await open({
      ...inOperationUnchecked,
      yearlyReceipts: [{ transactionId: "y1", year: 2026, receiptNumber: "RK-9", checked: null }],
      outages: [
        {
          id: "o1",
          kind: "deviceFailed",
          startedAt: at(1, 8, 0),
          affectedCount: 4,
          over48h: true,
        },
      ],
      warnings: [
        "startReceiptUnchecked",
        "yearlyReceiptUnchecked",
        "outageOver48h",
        "exportDue",
        "certificateExpiring",
        "missingRksvCategory",
        "noReceiptPrinter",
        "companyProfileIncomplete",
        "scuStepMissing",
      ],
    });

    const warnings = screen.getByRole("list", { name: "Hinweise" });
    const lines = within(warnings)
      .getAllByRole("listitem")
      .map((item) => text(item));
    expect(lines).toEqual([
      "Startbeleg mit der BMF-App „Belegcheck“ prüfen.",
      "Jahresbeleg 2026 bis 15.02.2027 mit der BMF-App prüfen.",
      "Ausfall seit mehr als 48 Stunden: An FinanzOnline melden (Kassen-ID KASSA-0001, Beginn 01.03.2026 08:00).",
      "Letzter DEP-Export ist älter als 3 Monate. Bitte exportieren und extern sichern.",
      "Steuersätze ohne RKSV-Kategorie. Steuersätze",
      "Kein Bondrucker zugeordnet. Stammdaten",
      "Firmendaten unvollständig. Firmendaten",
      "Signaturerstellungseinheit noch nicht als registriert markiert.",
    ]);
    expect(within(warnings).getByRole("link", { name: "Steuersätze" }).getAttribute("href")).toBe(
      "/admin/steuersaetze",
    );
    expect(within(warnings).getByRole("link", { name: "Stammdaten" }).getAttribute("href")).toBe(
      "/admin/kassen/r1",
    );
    expect(within(warnings).getByRole("link", { name: "Firmendaten" }).getAttribute("href")).toBe(
      "/admin/firmendaten",
    );
  });

  it("shows no warning list without warnings", async () => {
    await open(connected);

    expect(screen.queryByRole("list", { name: "Hinweise" })).toBeNull();
  });

  describe("step 1: queue", () => {
    it("connects with If-Match and shows the Kassen-ID, with the check in progress meanwhile", async () => {
      const user = userEvent.setup();
      let release: (response: Response) => void = () => {};
      handlerExtra = (method, path) => {
        if (method === "PUT" && path === `/api/registers/${id}/fiscal/queue`) {
          return new Promise<Response>((resolve) => (release = resolve)) as never;
        }
        return undefined;
      };
      await open(base);

      await user.type(screen.getByLabelText("Queue-ID"), queueId);
      await user.click(screen.getByRole("button", { name: "Verbinden" }));

      expect(await screen.findByText("Verbindung wird geprüft …")).toBeTruthy();
      const put = calls("PUT", `/api/registers/${id}/fiscal/queue`)[0]!;
      expect((put[1] as RequestInit).headers).toMatchObject({ "If-Match": '"4"' });
      expect(body(put)).toEqual({ queueId });

      fiscal = connected;
      release(json(200, connected, { ETag: '"5"' }));

      await waitFor(() =>
        expect(text(step("fiskaltrust-Queue verbinden"))).toContain("KASSA-0001"),
      );
      expect(screen.getByTestId("fiscal-status").textContent).toContain(
        "Verbunden – Startbeleg fehlt",
      );
      expect(screen.queryByText("Verbindung wird geprüft …")).toBeNull();
    });

    it("refuses an input that is not a UUID without a request", async () => {
      const user = userEvent.setup();
      await open(base);

      await user.type(screen.getByLabelText("Queue-ID"), "keine-uuid");
      await user.click(screen.getByRole("button", { name: "Verbinden" }));

      expect(await screen.findByText("Bitte eine gültige Queue-ID eingeben (UUID).")).toBeTruthy();
      expect(calls("PUT", `/api/registers/${id}/fiscal/queue`)).toHaveLength(0);
    });

    it.each([
      ["middlewareNotSetUp", {}, "Die fiskaltrust-Verbindung ist noch nicht eingerichtet."],
      ["middlewareNotConnected", {}, "Die fiskaltrust-Verbindung ist nicht hergestellt."],
      ["queueUnknown", {}, "fiskaltrust kennt diese Queue nicht."],
      [
        "queueInUse",
        { details: { register: "Kassa 2" } },
        "Diese Queue ist bereits mit der Kassa Kassa 2 verbunden.",
      ],
      ["cardPaymentRunning", {}, "Auf dieser Kassa läuft gerade eine Kartenzahlung."],
      ["startReceiptExists", {}, "Der Startbeleg wurde bereits erstellt."],
    ])("answers the refusal %s at the field", async (code, extra, message) => {
      const user = userEvent.setup();
      handlerExtra = (method, path) =>
        method === "PUT" && path === `/api/registers/${id}/fiscal/queue`
          ? json(409, { code, ...extra }, { "Content-Type": "application/problem+json" })
          : undefined;
      await open(base);

      await user.type(screen.getByLabelText("Queue-ID"), queueId);
      await user.click(screen.getByRole("button", { name: "Verbinden" }));

      const alert = await screen.findByTestId("fiscal-queue-error");
      expect(text(alert)).toContain(message);
      expect(within(alert).queryByRole("link")).toBeNull();
      // Nothing was saved: the field keeps the input and the status stays.
      expect((screen.getByLabelText("Queue-ID") as HTMLInputElement).value).toBe(queueId);
      expect(screen.getByTestId("fiscal-status").textContent).toBe("Nicht fiskalisiert");
    });

    it("is read-only once the start receipt exists", async () => {
      await open(inOperationUnchecked);

      const field = screen.getByLabelText("Queue-ID") as HTMLInputElement;
      expect(field.readOnly).toBe(true);
      expect(field.value).toBe(queueId);
      expect(screen.queryByRole("button", { name: "Verbinden" })).toBeNull();
    });
  });

  describe("steps 2 and 3: FinanzOnline", () => {
    it("shows the device values and marks the shared step done once for all registers", async () => {
      const user = userEvent.setup();
      handlerExtra = (method, path) => {
        if (method === "PUT" && path === "/api/fiscal/settings/scu-registered") {
          settingsBody = { ...settings, scuRegistered: stamp };
          return json(200, settingsBody);
        }
        return undefined;
      };
      await open(connected);

      const item = step("Signaturerstellungseinheit in FinanzOnline registrieren");
      expect(text(item)).toContain("Art: Signaturerstellungseinheit (A-Trust, Cloud)");
      expect(text(item)).toContain("Seriennummer des Zertifikats: erscheint nach dem Startbeleg");
      expect(text(item)).toContain("Gilt für alle Kassen.");

      await user.click(within(item).getByRole("button", { name: "Als erledigt markieren" }));

      await waitFor(() =>
        expect(text(step("Signaturerstellungseinheit in FinanzOnline registrieren"))).toContain(
          "Erledigt am 02.03.2026 von Max Beispiel",
        ),
      );
      expect(calls("PUT", "/api/fiscal/settings/scu-registered")).toHaveLength(1);
    });

    it("shows the certificate serial with a copy action", async () => {
      const user = userEvent.setup();
      settingsBody = { ...settings, scuRegistered: stamp, certificateSerial: "5A3F10" };
      await open({ ...inOperationUnchecked });

      const item = step("Signaturerstellungseinheit in FinanzOnline registrieren");
      expect(text(item)).toContain("Seriennummer des Zertifikats: 5A3F10");
      expect(text(item)).toContain("Erledigt am 02.03.2026 von Max Beispiel");
      await user.click(
        within(item).getByRole("button", { name: "Seriennummer des Zertifikats kopieren" }),
      );
      expect(await navigator.clipboard.readText()).toBe("5A3F10");
    });

    it("shows Kassen-ID and the AES key hint and marks the register step done", async () => {
      const user = userEvent.setup();
      handlerExtra = (method, path) => {
        if (method === "PUT" && path === `/api/registers/${id}/fiscal/steps/fonRegistered`) {
          fiscal = { ...connected, steps: { ...emptySteps, fonRegistered: stamp } };
          return json(200, fiscal);
        }
        return undefined;
      };
      await open(connected);

      const item = step("Kassa in FinanzOnline registrieren");
      expect(text(item)).toContain("Kassenidentifikationsnummer: KASSA-0001");
      expect(text(item)).toContain(
        `AES-Schlüssel: im fiskaltrust-Portal unter Konfiguration › Queue › ${queueId} (RKSV)`,
      );
      await user.click(
        within(item).getByRole("button", { name: "Kassenidentifikationsnummer kopieren" }),
      );
      expect(await navigator.clipboard.readText()).toBe("KASSA-0001");

      await user.click(within(item).getByRole("button", { name: "Als erledigt markieren" }));

      await waitFor(() =>
        expect(text(step("Kassa in FinanzOnline registrieren"))).toContain(
          "Erledigt am 02.03.2026 von Max Beispiel",
        ),
      );
      expect(calls("PUT", `/api/registers/${id}/fiscal/steps/fonRegistered`)).toHaveLength(1);
    });
  });

  describe("step 4: start receipt", () => {
    const created = {
      transactionId: "t1",
      number: 1,
      kind: "start",
      fiscal: { status: "signed", receiptNumber: "RK-1" },
      receiptPrint: { id: "pr1", outcome: "queued" },
    };

    function serveStart(prints: Response[]) {
      const queue = [...prints];
      handlerExtra = (method, path) => {
        if (method === "POST" && path === `/api/registers/${id}/special-receipts`) {
          fiscal = inOperationUnchecked;
          return json(201, created);
        }
        if (method === "GET" && path === `/api/pos/registers/${id}/receipt-prints/pr1`) {
          return queue.length > 1 ? queue.shift() : queue[0];
        }
        return undefined;
      };
    }

    it("is disabled with the reason of each missing precondition", async () => {
      await open({ ...connected, warnings: ["noReceiptPrinter"] });

      const button = screen.getByRole("button", { name: "Startbeleg erstellen" });
      expect(button.hasAttribute("disabled")).toBe(true);
      const reason = document.getElementById(button.getAttribute("aria-describedby") ?? "");
      expect(reason?.textContent).toBe("Kein Bondrucker zugeordnet.");
    });

    it("names the missing queue as the reason before the queue is connected", async () => {
      await open(base);

      const button = screen.getByRole("button", { name: "Startbeleg erstellen" });
      expect(button.hasAttribute("disabled")).toBe(true);
      expect(text(step("Startbeleg erstellen"))).toContain("Zuerst die Queue verbinden.");
    });

    it("asks for confirmation, creates the receipt with a new id and follows the print", async () => {
      const user = userEvent.setup();
      serveStart([
        json(200, { outcome: "pending", variant: "original", fiscal: {} }),
        json(200, {
          outcome: "sent",
          variant: "original",
          fiscal: { status: "signed", receiptNumber: "RK-1" },
        }),
      ]);
      await open(connected);

      await user.click(screen.getByRole("button", { name: "Startbeleg erstellen" }));
      const dialog = await screen.findByRole("alertdialog", { name: "Startbeleg erstellen?" });
      expect(text(dialog)).toContain("Ab dann signiert die Kassa jeden Beleg.");
      expect(calls("POST", `/api/registers/${id}/special-receipts`)).toHaveLength(0);

      await user.click(within(dialog).getByRole("button", { name: "Startbeleg erstellen" }));

      expect(
        await screen.findByText("Startbeleg RK-1 gedruckt.", {}, { timeout: 4000 }),
      ).toBeTruthy();
      const post = calls("POST", `/api/registers/${id}/special-receipts`)[0]!;
      expect(body(post)).toMatchObject({ kind: "start" });
      expect(body(post).id).toMatch(/^[0-9a-f-]{36}$/);
      // The tab shows the new status after the reload.
      await waitFor(() =>
        expect(screen.getByTestId("fiscal-status").textContent).toBe(
          "In Betrieb – Startbeleg prüfen",
        ),
      );
    }, 10000);

    it("does nothing when the confirmation is cancelled", async () => {
      const user = userEvent.setup();
      await open(connected);

      await user.click(screen.getByRole("button", { name: "Startbeleg erstellen" }));
      await user.click(
        within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Abbrechen" }),
      );

      expect(calls("POST", `/api/registers/${id}/special-receipts`)).toHaveLength(0);
    });

    it.each([
      ["failed", "paperOut", "Der Beleg wurde nicht gedruckt: kein Papier."],
      ["failed", "printerOffline", "Der Beleg wurde nicht gedruckt: Drucker ist nicht bereit."],
      ["unknown", null, "Unklar, ob der Beleg gedruckt wurde. Bitte am Drucker prüfen."],
    ])("shows the print error text for %s (%s)", async (outcome, reason, message) => {
      const user = userEvent.setup();
      serveStart([json(200, { outcome, reason, variant: "original", fiscal: {} })]);
      await open(connected);

      await user.click(screen.getByRole("button", { name: "Startbeleg erstellen" }));
      await user.click(
        within(await screen.findByRole("alertdialog")).getByRole("button", {
          name: "Startbeleg erstellen",
        }),
      );

      expect(await screen.findByText(message)).toBeTruthy();
    });

    it("shows the refusal text when the server refuses the start receipt", async () => {
      const user = userEvent.setup();
      handlerExtra = (method, path) =>
        method === "POST" && path === `/api/registers/${id}/special-receipts`
          ? json(409, { code: "scuStepMissing" }, { "Content-Type": "application/problem+json" })
          : undefined;
      await open(connected);

      await user.click(screen.getByRole("button", { name: "Startbeleg erstellen" }));
      await user.click(
        within(await screen.findByRole("alertdialog")).getByRole("button", {
          name: "Startbeleg erstellen",
        }),
      );

      expect(
        await screen.findByText("Signaturerstellungseinheit noch nicht als registriert markiert."),
      ).toBeTruthy();
    });

    it("shows the created start receipt instead of the button", async () => {
      await open(inOperationUnchecked);

      const item = step("Startbeleg erstellen");
      expect(text(item)).toContain("Startbeleg RK-1 erstellt am 02.03.2026.");
      expect(within(item).queryByRole("button", { name: "Startbeleg erstellen" })).toBeNull();
    });
  });

  describe("step 5: check the start receipt", () => {
    it("marks the start receipt as checked", async () => {
      const user = userEvent.setup();
      handlerExtra = (method, path) => {
        if (method === "PUT" && path === `/api/registers/${id}/fiscal/steps/startReceiptChecked`) {
          fiscal = {
            ...inOperationUnchecked,
            startReceipt: { ...startReceipt, checked: stamp },
            warnings: [],
          };
          return json(200, fiscal);
        }
        return undefined;
      };
      await open(inOperationUnchecked);

      const item = step("Startbeleg mit der BMF-App prüfen");
      await user.click(
        within(item).getByRole("button", { name: "Geprüft – als erledigt markieren" }),
      );

      await waitFor(() =>
        expect(text(step("Startbeleg mit der BMF-App prüfen"))).toContain(
          "Erledigt am 02.03.2026 von Max Beispiel",
        ),
      );
      expect(screen.getByTestId("fiscal-status").textContent).toBe("In Betrieb");
    });

    it("offers no action before the start receipt exists", async () => {
      await open(connected);

      expect(within(step("Startbeleg mit der BMF-App prüfen")).queryByRole("button")).toBeNull();
    });
  });

  it("shows an error with a retry when the fiscal data cannot be read", async () => {
    handlerExtra = (method, path) =>
      method === "GET" && path === `/api/registers/${id}/fiscal`
        ? new Response(null, { status: 500 })
        : undefined;
    renderAt(`/admin/kassen/${id}/fiskalisierung`);

    expect(await screen.findByRole("button", { name: "Erneut versuchen" })).toBeTruthy();
    expect(screen.queryByRole("heading", { level: 2, name: "Einrichtung" })).toBeNull();
  });

  it("has no accessibility violations", async () => {
    await open({
      ...inOperationUnchecked,
      pendingCount: 2,
      warnings: ["startReceiptUnchecked", "exportDue"],
    });

    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no accessibility violations before the queue is connected", async () => {
    await open({ ...base, warnings: ["noReceiptPrinter"] });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
