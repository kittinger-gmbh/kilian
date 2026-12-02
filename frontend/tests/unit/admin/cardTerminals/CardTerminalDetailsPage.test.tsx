import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../../src/i18n/de";
import { setViewport } from "../../shellTestUtils";
import { json, renderAt, text } from "../../detailsTestUtils";

// Contract: ui-routes.md "Admin: terminal details". Groups Gerät, Menüsperre, Kassen, Verlauf. The PIN is fetched only on
// "PIN anzeigen", is not in the DOM while hidden and is dropped when the page is left. Renewal is confirmed.

const base = {
  id: "t1",
  name: "Solo Theke",
  status: "online",
  isActive: true,
  menuLock: { active: true, state: "active", error: null },
  registers: [
    { id: "r1", name: "Kassa 1" },
    { id: "r2", name: "Kassa 2" },
  ],
  etag: '"1"',
  deviceModel: "SumUp Solo",
  deviceIdentifier: "SN-4711",
  firmwareVersion: "2.5.0",
  batteryLevel: 80,
  connectionType: "WLAN",
  lastActivity: "2026-03-12T09:30:00",
  unpairedAtSumUp: false,
  created: { at: "2026-03-01T10:00:00", by: "Erika Muster" },
  lastChanged: { at: "2026-03-02T10:00:00", by: "Erika Muster" },
};
/** A terminal whose lock state is `state` (R17); `inactive` is the only one that blocks payments. */
const withLock = (state: string, error: string | null = null) => ({
  ...base,
  id: "t2",
  name: "Solo Alt",
  status: state === "inactive" ? "lockInactive" : "online",
  menuLock: { active: false, state, error },
  registers: [],
  etag: '"2"',
});
const locked = withLock("inactive");
const unavailable = withLock("unavailable");
const unknown = withLock("unknown");

const history = [
  {
    id: 1,
    event: "Created",
    occurredAt: "2026-03-01T10:00:00",
    by: "Erika Muster",
    changes: [{ field: "name", old: null, new: "Solo Theke" }],
  },
];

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

const calls = (method: string, path: string) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      new URL(String(url), "http://localhost").pathname === path &&
      (init?.method ?? "GET") === method,
  );

const header = (call: unknown[], name: string) =>
  new Headers((call[1] as RequestInit).headers).get(name);

/** Standard handler: the terminal `current` with its PIN, history and an empty register list. */
function standard(current: Record<string, unknown>, pin = "482913") {
  return (method: string, path: string): Response | Promise<Response> => {
    if (method === "GET" && path === `/api/card-terminals/${current.id}`)
      return json(200, current, { ETag: String(current.etag) });
    if (method === "GET" && path === `/api/card-terminals/${current.id}/history`)
      return json(200, history);
    if (method === "GET" && path === `/api/card-terminals/${current.id}/pin`)
      return json(200, { pin }, { "Cache-Control": "no-store" });
    if (method === "GET" && path === "/api/card-terminals") return json(200, [current]);
    return new Response(null, { status: 404 });
  };
}

describe("Kartenterminal details (admin)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve(standard(base));
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the device group with model, serial number, software, battery, connection and last activity", async () => {
    renderAt("/admin/kartenterminals/t1");

    const device = await screen.findByRole("group", { name: "Gerät" });
    expect(text(device)).toContain("SumUp Solo");
    expect(text(device)).toContain("SN-4711");
    expect(text(device)).toContain("2.5.0");
    expect(text(device)).toContain("80 %");
    expect(text(device)).toContain("WLAN");
    expect(text(device)).toContain("Zuletzt aktiv 12.03.2026 09:30");
  });

  it("warns when the terminal is no longer paired at SumUp", async () => {
    serve(standard({ ...base, unpairedAtSumUp: true }));
    renderAt("/admin/kartenterminals/t1");

    expect(
      await screen.findByText(
        "Das Terminal ist bei SumUp nicht mehr gekoppelt. Bitte entfernen und neu hinzufügen.",
      ),
    ).toBeTruthy();
  });

  it("reveals the PIN only on request and hides it again", async () => {
    renderAt("/admin/kartenterminals/t1");

    await screen.findByRole("button", { name: t("cardTerminals.pin.show") });
    expect(screen.queryByText("482913")).toBeNull();
    expect(calls("GET", "/api/card-terminals/t1/pin")).toHaveLength(0);

    await userEvent.click(screen.getByRole("button", { name: t("cardTerminals.pin.show") }));

    expect(await screen.findByText("482913")).toBeTruthy();
    expect(calls("GET", "/api/card-terminals/t1/pin")).toHaveLength(1);
    const hide = screen.getByRole("button", { name: t("cardTerminals.pin.hide") });
    expect(hide.getAttribute("aria-pressed")).toBe("true");

    await userEvent.click(hide);

    expect(screen.queryByText("482913")).toBeNull();
    expect(
      screen
        .getByRole("button", { name: t("cardTerminals.pin.show") })
        .getAttribute("aria-pressed"),
    ).toBe("false");
  });

  it("drops a revealed PIN when the page is left", async () => {
    serve(standard(base));
    const router = renderAt("/admin/kartenterminals/t1");
    await userEvent.click(await screen.findByRole("button", { name: t("cardTerminals.pin.show") }));
    expect(await screen.findByText("482913")).toBeTruthy();

    await router.navigate("/admin/kartenterminals");

    await waitFor(() => expect(screen.queryByText("482913")).toBeNull());
  });

  it("renews the PIN after confirmation with If-Match and shows the new PIN", async () => {
    serve((method, path) => {
      if (method === "POST" && path === "/api/card-terminals/t1/pin")
        return json(200, { pin: "731845" }, { ETag: '"2"' });
      return standard(base)(method, path);
    });
    renderAt("/admin/kartenterminals/t1");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.pin.renew") }),
    );

    const dialog = await screen.findByRole("alertdialog");
    expect(
      within(dialog).getByText(
        "Eine neue PIN wird am Terminal gesetzt. Die bisherige PIN gilt danach nicht mehr.",
      ),
    ).toBeTruthy();
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.pin.renew.confirm") }),
    );

    expect(await screen.findByText("731845")).toBeTruthy();
    expect(screen.getByText(t("cardTerminals.pin.renewed"))).toBeTruthy();
    expect(header(calls("POST", "/api/card-terminals/t1/pin")[0]!, "If-Match")).toBe('"1"');
  });

  it("keeps the old PIN when the terminal cannot be reached for a renewal", async () => {
    serve((method, path) => {
      if (method === "POST" && path === "/api/card-terminals/t1/pin")
        return json(409, { status: 409, code: "pinUnavailable" });
      return standard(base)(method, path);
    });
    renderAt("/admin/kartenterminals/t1");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.pin.renew") }),
    );
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.pin.renew.confirm") }),
    );

    expect(await screen.findByText(t("cardTerminals.pin.unavailable"))).toBeTruthy();
  });

  it("lists the assigned registers as links, or says that none is assigned", async () => {
    renderAt("/admin/kartenterminals/t1");
    const registers = await screen.findByRole("group", { name: "Kassen" });
    expect(within(registers).getByRole("link", { name: "Kassa 1" }).getAttribute("href")).toBe(
      "/admin/kassen/r1",
    );

    serve(standard(locked));
    renderAt("/admin/kartenterminals/t2");
    expect(await screen.findByText(t("cardTerminals.registers.none"))).toBeTruthy();
  });

  it("shows the active lock with the PIN buttons", async () => {
    renderAt("/admin/kartenterminals/t1");

    const lock = await screen.findByRole("group", { name: "Menüsperre" });
    expect(within(lock).getByText("Menüsperre aktiv")).toBeTruthy();
    expect(within(lock).getByRole("button", { name: "PIN anzeigen" })).toBeTruthy();
    expect(within(lock).getByRole("button", { name: "PIN neu erzeugen" })).toBeTruthy();
    expect(within(lock).queryByRole("button", { name: /Menüsperre/ })).toBeNull();
  });

  it("shows an unavailable lock as information with a retry and no PIN buttons", async () => {
    serve(standard(unavailable));
    renderAt("/admin/kartenterminals/t2");

    const lock = await screen.findByRole("group", { name: "Menüsperre" });
    expect(within(lock).getByText("Menüsperre nicht verfügbar")).toBeTruthy();
    expect(
      within(lock).getByText(
        "Die Software des Terminals unterstützt die Menüsperre noch nicht. Kartenzahlungen sind trotzdem möglich.",
      ),
    ).toBeTruthy();
    expect(within(lock).getByRole("button", { name: "Menüsperre erneut versuchen" })).toBeTruthy();
    expect(within(lock).queryByRole("button", { name: "PIN neu erzeugen" })).toBeNull();
    expect(within(lock).queryByRole("button", { name: "PIN anzeigen" })).toBeNull();
    // Not a warning: no payment sentence, no alert styling.
    expect(
      within(lock).queryByText(
        "Ohne aktive Menüsperre kann das Terminal nicht für Zahlungen verwendet werden.",
      ),
    ).toBeNull();
    expect(lock.querySelector("[class*='warning']")).toBeNull();
  });

  it("shows an unknown lock with its reason and the retry", async () => {
    serve(
      standard({
        ...unknown,
        menuLock: { active: false, state: "unknown", error: "readerOffline" },
      }),
    );
    renderAt("/admin/kartenterminals/t2");

    const lock = await screen.findByRole("group", { name: "Menüsperre" });
    expect(within(lock).getByText("Menüsperre: Unterstützung unbekannt")).toBeTruthy();
    expect(
      within(lock).getByText(
        "Ob die Software des Terminals die Menüsperre unterstützt, ist nicht bekannt. Kartenzahlungen sind trotzdem möglich.",
      ),
    ).toBeTruthy();
    expect(within(lock).getByText("Das Terminal war nicht erreichbar.")).toBeTruthy();
    expect(within(lock).getByRole("button", { name: "Menüsperre erneut versuchen" })).toBeTruthy();
    expect(within(lock).queryByRole("button", { name: "PIN neu erzeugen" })).toBeNull();
  });

  it("shows an unknown lock without a reason when no attempt failed", async () => {
    serve(standard(unknown));
    renderAt("/admin/kartenterminals/t2");

    const lock = await screen.findByRole("group", { name: "Menüsperre" });
    expect(within(lock).getByText("Menüsperre: Unterstützung unbekannt")).toBeTruthy();
    expect(within(lock).queryByText("Das Terminal war nicht erreichbar.")).toBeNull();
    expect(
      within(lock).queryByText(
        "Ohne aktive Menüsperre kann das Terminal nicht für Zahlungen verwendet werden.",
      ),
    ).toBeNull();
  });

  it("shows the warning, the reason, the payment sentence and the primary button for an inactive lock", async () => {
    serve(standard(withLock("inactive", "readerOffline")));
    renderAt("/admin/kartenterminals/t2");

    const lock = await screen.findByRole("group", { name: "Menüsperre" });
    expect(within(lock).getByText("Menüsperre nicht aktiv")).toBeTruthy();
    expect(within(lock).getByText("Das Terminal war nicht erreichbar.")).toBeTruthy();
    expect(
      within(lock).getByText(
        "Ohne aktive Menüsperre kann das Terminal nicht für Zahlungen verwendet werden.",
      ),
    ).toBeTruthy();
    expect(within(lock).getByRole("button", { name: "Menüsperre aktivieren" })).toBeTruthy();
    expect(within(lock).queryByRole("button", { name: "PIN neu erzeugen" })).toBeNull();
  });

  it.each([
    ["readerOffline", "Das Terminal war nicht erreichbar."],
    ["actionFailed", "Das Terminal hat die Einstellung nicht übernommen."],
    ["timeout", "Das Terminal hat die Einstellung nicht übernommen."],
    ["serviceUnavailable", "SumUp ist gerade nicht erreichbar."],
  ])("explains the lock error %s", async (error, reason) => {
    serve(standard(withLock("inactive", error)));
    renderAt("/admin/kartenterminals/t2");

    expect(await screen.findByText(reason)).toBeTruthy();
  });

  it("retries an unavailable lock, announces the busy text and shows the PIN buttons when it is active", async () => {
    let current: Record<string, unknown> = unavailable;
    let release: () => void = () => {};
    serve(async (method, path) => {
      if (method === "POST" && path === "/api/card-terminals/t2/menu-lock") {
        await new Promise<void>((resolve) => (release = resolve));
        current = {
          ...unavailable,
          menuLock: { active: true, state: "active", error: null },
          etag: '"3"',
        };
        return json(200, current, { ETag: '"3"' });
      }
      return standard(current as typeof unavailable)(method, path);
    });
    renderAt("/admin/kartenterminals/t2");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.lock.retry") }),
    );

    expect(await screen.findByRole("button", { name: "Wird versucht …" })).toBeTruthy();
    release();

    expect(await screen.findByRole("button", { name: t("cardTerminals.pin.show") })).toBeTruthy();
    expect(screen.getByText("Menüsperre aktiv")).toBeTruthy();
    expect(screen.getAllByText("Menüsperre von Kartenterminal Solo Alt aktiviert.")).toHaveLength(
      1,
    );
    expect(header(calls("POST", "/api/card-terminals/t2/menu-lock")[0]!, "If-Match")).toBe('"2"');
  });

  it("shows the unchanged state with the same text when the retry does not change it", async () => {
    serve((method, path) => {
      if (method === "POST" && path === "/api/card-terminals/t2/menu-lock")
        return json(200, unavailable, { ETag: '"2"' });
      return standard(unavailable)(method, path);
    });
    renderAt("/admin/kartenterminals/t2");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.lock.retry") }),
    );

    await waitFor(() => expect(calls("POST", "/api/card-terminals/t2/menu-lock")).toHaveLength(1));
    const lock = await screen.findByRole("group", { name: "Menüsperre" });
    await waitFor(() =>
      expect(
        within(lock).getByRole("button", { name: "Menüsperre erneut versuchen" }),
      ).toBeTruthy(),
    );
    expect(screen.getByText("Menüsperre nicht verfügbar")).toBeTruthy();
    expect(screen.queryByText("Menüsperre von Kartenterminal Solo Alt aktiviert.")).toBeNull();
    expect(document.activeElement).toBe(
      within(lock).getByRole("button", { name: "Menüsperre erneut versuchen" }),
    );
  });

  it("turns an inactive lock on with Menüsperre aktivieren and shows the PIN button afterwards", async () => {
    let current: Record<string, unknown> = locked;
    serve((method, path) => {
      if (method === "POST" && path === "/api/card-terminals/t2/menu-lock") {
        current = {
          ...locked,
          status: "online",
          menuLock: { active: true, state: "active", error: null },
          etag: '"3"',
        };
        return json(200, current, { ETag: '"3"' });
      }
      return standard(current as typeof locked)(method, path);
    });
    renderAt("/admin/kartenterminals/t2");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.lock.activate") }),
    );

    expect(await screen.findByRole("button", { name: t("cardTerminals.pin.show") })).toBeTruthy();
    expect(header(calls("POST", "/api/card-terminals/t2/menu-lock")[0]!, "If-Match")).toBe('"2"');
  });

  it("shows the refusal text for a 409 menuLockUnavailable on renewing the PIN", async () => {
    serve((method, path) => {
      if (method === "POST" && path === "/api/card-terminals/t1/pin")
        return json(409, { status: 409, code: "menuLockUnavailable" });
      return standard(base)(method, path);
    });
    renderAt("/admin/kartenterminals/t1");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.pin.renew") }),
    );
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.pin.renew.confirm") }),
    );

    expect(
      await screen.findByText("Die Software des Terminals unterstützt die Menüsperre noch nicht."),
    ).toBeTruthy();
  });

  it("shows the software version only as information and no firmware hint anywhere", async () => {
    serve(standard(unavailable));
    renderAt("/admin/kartenterminals/t2");

    const device = await screen.findByRole("group", { name: "Gerät" });
    expect(text(device)).toContain("2.5.0");
    expect(document.body.textContent).not.toMatch(/Aktualisierung|aktualisieren|verfügbar sein/);
    expect(document.body.textContent).not.toContain("zu alt");
  });

  it("removes a terminal after confirmation and names the assigned registers on refusal", async () => {
    serve((method, path) => {
      if (method === "DELETE" && path === "/api/card-terminals/t1")
        return json(409, {
          status: 409,
          code: "terminalAssigned",
          registers: ["Kassa 1", "Kassa 2"],
        });
      return standard(base)(method, path);
    });
    renderAt("/admin/kartenterminals/t1");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.action.remove") }),
    );

    const dialog = await screen.findByRole("alertdialog");
    expect(
      within(dialog).getByText(
        "Das Kartenterminal wird bei SumUp entkoppelt. Danach am Terminal Verbindungen → API → Trennen wählen.",
      ),
    ).toBeTruthy();
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.remove.confirm") }),
    );

    expect(
      await screen.findByText(
        "Das Kartenterminal ist noch folgenden Kassen zugeordnet: Kassa 1, Kassa 2.",
      ),
    ).toBeTruthy();
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("deactivates the terminal with If-Match after confirmation", async () => {
    serve((method, path) => {
      if (method === "PUT" && path === "/api/card-terminals/t1/active")
        return json(200, { ...base, isActive: false, status: "inactive" }, { ETag: '"4"' });
      return standard(base)(method, path);
    });
    renderAt("/admin/kartenterminals/t1");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.action.deactivate") }),
    );
    const dialog = await screen.findByRole("alertdialog");
    await userEvent.click(
      within(dialog).getByRole("button", { name: t("cardTerminals.deactivate.confirm") }),
    );

    await waitFor(() => expect(calls("PUT", "/api/card-terminals/t1/active")).toHaveLength(1));
    const call = calls("PUT", "/api/card-terminals/t1/active")[0]!;
    expect(JSON.parse((call[1] as RequestInit).body as string)).toEqual({ isActive: false });
    expect(header(call, "If-Match")).toBe('"1"');
  });

  it("renames the terminal and sends the new name with If-Match", async () => {
    serve((method, path) => {
      if (method === "PUT" && path === "/api/card-terminals/t1")
        return json(200, { ...base, name: "Theke neu" }, { ETag: '"5"' });
      return standard(base)(method, path);
    });
    renderAt("/admin/kartenterminals/t1");
    await userEvent.click(
      await screen.findByRole("button", { name: t("cardTerminals.action.rename") }),
    );

    const dialog = await screen.findByRole("dialog");
    const name = within(dialog).getByRole("textbox", { name: t("cardTerminals.field.name") });
    await userEvent.clear(name);
    await userEvent.type(name, "Theke neu");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() => expect(calls("PUT", "/api/card-terminals/t1")).toHaveLength(1));
    const call = calls("PUT", "/api/card-terminals/t1")[0]!;
    expect(JSON.parse((call[1] as RequestInit).body as string)).toEqual({ name: "Theke neu" });
    expect(header(call, "If-Match")).toBe('"1"');
    expect(await screen.findByText(t("cardTerminals.renamed", { name: "Theke neu" }))).toBeTruthy();
  });

  it("shows the history of the terminal", async () => {
    renderAt("/admin/kartenterminals/t1");

    expect(await screen.findByText("Gekoppelt")).toBeTruthy();
  });

  it("has no accessibility violations", async () => {
    renderAt("/admin/kartenterminals/t1");
    await screen.findByRole("group", { name: "Gerät" });

    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});
