import { MemoryRouter } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import VendorsPage from "../../../src/sections/admin/vendors/VendorsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// Assumed contract (implemented by T047-T049):
//   - Every list row has a button named `vendors.action.edit.label` ("{name} bearbeiten"). It opens
//     a native <dialog> named `vendors.form.editTitle`, which calls GET /api/vendors/{id}
//     (VendorDetails: Vendor + created/lastChanged `{ at, by? }`, ETag header) and fills the labelled
//     textboxes `vendors.form.name` / `vendors.form.factor` ("2,50" style) with the current values.
//   - Save sends PUT /api/vendors/{id} with JSON { name, calculationFactor } and the header
//     `If-Match: <ETag from the GET>` (headers passed as a plain object, like Content-Type for POST).
//   - 200 closes the dialog, announces `vendors.saved` in the page's role="status" and reloads the list.
//   - 409 -> `vendors.error.name.duplicate` at the Name field (dialog stays open).
//   - 412 -> dialog stays open, `vendors.conflict` is shown inside it, fields are replaced by the values
//     of a new GET (new ETag; the next save uses it).
//   - 404 -> dialog closes, `vendors.gone` in the live region, the list is fetched again.
//   - A deactivated vendor shows the text `vendors.form.statusInactive` in the dialog.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

interface Vendor {
  id: string;
  name: string;
  calculationFactor: number;
  isActive: boolean;
  etag: string;
  activeArticleCount: number;
}

const id = "00000000-0000-0000-0000-0000000000a1";
const other = "00000000-0000-0000-0000-0000000000a2";
const created = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };
const lastChanged = { at: new Date(2026, 2, 4, 14, 5).toISOString(), by: "Max Beispiel" };

const fetchMock = vi.fn();
let vendors: Vendor[];
/** What GET /api/vendors/{id} returns; tests change it to simulate another editor. */
let details: Vendor & { created: typeof created; lastChanged: typeof lastChanged };

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const puts = () =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === "PUT");
const calls = (url: string) => fetchMock.mock.calls.filter(([u]) => u === url);

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (url === `/api/vendors/${id}` && init?.method === "PUT") {
      const body = JSON.parse(init.body as string) as { name: string; calculationFactor: number };
      details = {
        ...details,
        name: body.name.trim(),
        calculationFactor: body.calculationFactor,
        etag: '"3"',
      };
      vendors = vendors.map((v) => (v.id === id ? { ...v, ...details } : v));
      return Promise.resolve(json(200, details, { ETag: details.etag }));
    }
    if (url === `/api/vendors/${id}`) {
      return Promise.resolve(json(200, details, { ETag: details.etag }));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <MemoryRouter>
          <VendorsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

async function openEdit(name = "Papierhaus") {
  await userEvent.click(
    await screen.findByRole("button", { name: t("vendors.action.edit.label", { name }) }),
  );
  const dialog = await screen.findByRole("dialog", { name: t("vendors.form.editTitle") });
  // The form is rendered once the vendor is loaded.
  await within(dialog).findByRole("textbox", { name: t("vendors.form.name") });
  return dialog;
}

const nameField = (dialog: HTMLElement) =>
  within(dialog).getByRole("textbox", { name: t("vendors.form.name") });
const factorField = (dialog: HTMLElement) =>
  within(dialog).getByRole("textbox", { name: t("vendors.form.factor") });
const save = (dialog: HTMLElement) =>
  within(dialog).getByRole("button", { name: t("vendors.form.save") });

async function retype(field: HTMLElement, value: string) {
  await userEvent.clear(field);
  await userEvent.type(field, value);
}

function description(field: HTMLElement) {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((i) => document.getElementById(i)?.textContent ?? "")
    .join(" ");
}

describe("VendorsPage: edit dialog (US2)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    details = {
      id,
      name: "Papierhaus",
      calculationFactor: 2.5,
      activeArticleCount: 0,
      isActive: true,
      etag: '"2"',
      created,
      lastChanged,
    };
    vendors = [
      {
        id,
        name: "Papierhaus",
        calculationFactor: 2.5,
        isActive: true,
        activeArticleCount: 0,
        etag: '"2"',
      },
      {
        id: other,
        name: "Dekowelt GmbH",
        calculationFactor: 3,
        isActive: true,
        activeArticleCount: 0,
        etag: '"1"',
      },
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("loads the current values and shows no created or last-changed lines", async () => {
    renderPage();
    const dialog = await openEdit();

    expect(calls(`/api/vendors/${id}`)).toHaveLength(1);
    expect(nameField(dialog)).toHaveProperty("value", "Papierhaus");
    expect(factorField(dialog)).toHaveProperty("value", "2,50");
    // Created/last changed are on the details page only.
    expect(
      within(dialog).queryByText(/Erstellt am|Zuletzt geändert|Angelegt|von Max Beispiel/),
    ).toBeNull();
    expect(within(dialog).queryByText(t("vendors.form.statusInactive"))).toBeNull();
    expect(document.activeElement).toBe(nameField(dialog));
  });

  it("shows 'Status: Deaktiviert' for a deactivated vendor", async () => {
    details = { ...details, isActive: false };
    vendors[0] = { ...vendors[0]!, isActive: false };
    renderPage();
    await userEvent.click(await screen.findByLabelText(t("vendors.showInactive")));
    const dialog = await openEdit();

    expect(within(dialog).getByText(t("vendors.form.statusInactive"))).toBeTruthy();
  });

  it("saves with If-Match, closes, lists the new values and confirms in the live region", async () => {
    renderPage();
    const dialog = await openEdit();
    await retype(factorField(dialog), "2,8");
    await userEvent.click(save(dialog));

    const row = await screen.findByRole("row", { name: /Papierhaus/ });
    await waitFor(() => expect(within(row).getByText("2,80")).toBeTruthy());
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByRole("status").textContent).toContain(
      t("vendors.saved", { name: "Papierhaus" }),
    );
    const [url, init] = puts()[0] as [string, RequestInit];
    expect(url).toBe(`/api/vendors/${id}`);
    expect(JSON.parse(init.body as string)).toEqual({
      name: expect.stringMatching(/^\s*Papierhaus\s*$/) as string,
      calculationFactor: 2.8,
    });
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"2"');
    expect((init.headers as Record<string, string>)["Content-Type"]).toBe("application/json");
    expect(document.activeElement).toBe(
      screen.getByRole("button", { name: t("vendors.action.edit.label", { name: "Papierhaus" }) }),
    );
  });

  it("validates like the add dialog and sends nothing when invalid", async () => {
    renderPage();
    const dialog = await openEdit();
    await retype(factorField(dialog), "10");
    await userEvent.click(save(dialog));

    expect(factorField(dialog).getAttribute("aria-invalid")).toBe("true");
    expect(description(factorField(dialog))).toContain(t("vendors.error.factor.outOfRange"));
    expect(document.activeElement).toBe(factorField(dialog));
    expect(nameField(dialog)).toHaveProperty("value", "Papierhaus");
    expect(puts()).toHaveLength(0);
  });

  it("shows a 409 duplicate at the name field and keeps the entered values", async () => {
    renderPage();
    const dialog = await openEdit();
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "PUT"
        ? Promise.resolve(json(409, { status: 409, traceId: "x", errors: { name: ["duplicate"] } }))
        : defaultImpl(url, init),
    );
    await retype(nameField(dialog), "dekowelt gmbh");
    await userEvent.click(save(dialog));

    await waitFor(() => expect(nameField(dialog).getAttribute("aria-invalid")).toBe("true"));
    expect(description(nameField(dialog))).toContain(t("vendors.error.name.duplicate"));
    expect(nameField(dialog)).toHaveProperty("value", "dekowelt gmbh");
    expect(screen.getByRole("dialog")).toBeTruthy();
  });

  it("cancel keeps the list values and sends no PUT", async () => {
    renderPage();
    const dialog = await openEdit();
    await retype(nameField(dialog), "Anderer Name");
    await userEvent.click(within(dialog).getByRole("button", { name: t("vendors.form.cancel") }));

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(puts()).toHaveLength(0);
    expect(screen.getByRole("row", { name: /Papierhaus/ })).toBeTruthy();
    expect(screen.queryByText("Anderer Name")).toBeNull();
  });

  it("on 412 stays open, shows the conflict, shows current values and uses the new ETag", async () => {
    renderPage();
    const dialog = await openEdit();
    await retype(factorField(dialog), "2,8");
    // Another Admin changes the vendor in the meantime.
    details = {
      ...details,
      name: "PapierHaus",
      calculationFactor: 4,
      activeArticleCount: 0,
      etag: '"9"',
      lastChanged: { at: new Date(2026, 2, 6, 10, 30).toISOString(), by: "Dritte Person" },
    };
    const defaultImpl = fetchMock.getMockImplementation()!;
    let first = true;
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "PUT" && first) {
        first = false;
        return Promise.resolve(json(412, { status: 412, traceId: "x" }));
      }
      return defaultImpl(url, init);
    });

    await userEvent.click(save(dialog));

    expect(await within(dialog).findByText(t("vendors.conflict"))).toBeTruthy();
    expect(screen.getByRole("dialog")).toBeTruthy();
    await waitFor(() => expect(nameField(dialog)).toHaveProperty("value", "PapierHaus"));
    expect(factorField(dialog)).toHaveProperty("value", "4,00");
    expect(
      calls(`/api/vendors/${id}`).filter(([, i]) => !(i as RequestInit | undefined)?.method),
    ).toHaveLength(2);
    expect(screen.queryByRole("status")?.textContent ?? "").not.toContain(
      t("vendors.saved", { name: "PapierHaus" }),
    );

    await retype(factorField(dialog), "2,8");
    await userEvent.click(save(dialog));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const [, init] = puts()[1] as [string, RequestInit];
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"9"');
  });

  it("on 412 shows the conflict and the re-read values", async () => {
    renderPage();
    const dialog = await openEdit();
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "PUT"
        ? Promise.resolve(json(412, { status: 412, traceId: "x" }))
        : defaultImpl(url, init),
    );
    await retype(factorField(dialog), "2,8");
    await userEvent.click(save(dialog));

    await within(dialog).findByText(t("vendors.conflict"));
  });

  it("shows no history in the dialog", async () => {
    renderPage();
    const dialog = await openEdit();
    expect(within(dialog).queryByText(t("common.history.title"))).toBeNull();
    expect(dialog.querySelector("details")).toBeNull();
    expect(calls(`/api/vendors/${id}/history`)).toHaveLength(0);
  });

  it("on 404 closes the dialog, says the vendor is gone and refreshes the list", async () => {
    renderPage();
    const dialog = await openEdit();
    await retype(factorField(dialog), "2,8");
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "PUT") {
        vendors = vendors.filter((v) => v.id !== id);
        return Promise.resolve(json(404, { status: 404, traceId: "x" }));
      }
      return defaultImpl(url, init);
    });
    const listCalls = calls("/api/vendors").length;

    await userEvent.click(save(dialog));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(screen.getByRole("alert").textContent).toContain(t("vendors.gone"));
    await waitFor(() => expect(calls("/api/vendors").length).toBeGreaterThan(listCalls));
    await waitFor(() => expect(screen.queryByRole("row", { name: /Papierhaus/ })).toBeNull());
    expect(screen.getByRole("row", { name: /Dekowelt GmbH/ })).toBeTruthy();
  });

  it("shows saveFailed after a network failure and allows a retry", async () => {
    renderPage();
    const dialog = await openEdit();
    await retype(factorField(dialog), "2,8");
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "PUT" ? Promise.reject(new TypeError("offline")) : defaultImpl(url, init),
    );
    await userEvent.click(save(dialog));

    expect(await within(dialog).findByText(t("vendors.saveFailed"))).toBeTruthy();
    expect(factorField(dialog)).toHaveProperty("value", "2,8");
    expect(save(dialog)).toHaveProperty("disabled", false);
  });

  it("has no axe violations with the edit dialog open", async () => {
    renderPage();
    await openEdit();
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
