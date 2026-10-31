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

// Assumed contract (implemented by T035-T038):
//   - `VendorsPage` is the default export of sections/admin/vendors/VendorsPage.tsx, takes no props
//     and is rendered inside AuthContext + SessionContext (no router needed).
//   - It reaches the API only through `createApiClient(useAuth())` and therefore through global
//     `fetch`; the tests answer GET/POST /api/vendors there and never call into the hook.
//   - The add dialog is a native <dialog> (role "dialog", named by `vendors.form.addTitle`) with the
//     labelled textboxes `vendors.form.name` and `vendors.form.factor`, and the buttons
//     `vendors.form.save` and `vendors.form.cancel`. The button `vendors.add` opens it.
//   - Field errors are elements referenced by the field's `aria-describedby`; `aria-invalid="true"`.
//   - The confirmation goes to the single `role="status"` element on the page, the save-failed text
//     is shown inside the dialog.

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

const fetchMock = vi.fn();
let vendors: Vendor[];

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

function posts() {
  return fetchMock.mock.calls.filter(
    ([, init]) => (init as RequestInit | undefined)?.method === "POST",
  );
}

/** Default fake server: lists `vendors` and creates vendors from POST bodies. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/vendors" && init?.method === "POST") {
      const body = JSON.parse(init.body as string) as { name: string; calculationFactor: number };
      const created: Vendor = {
        id: `00000000-0000-0000-0000-00000000000${vendors.length + 1}`,
        name: body.name.trim(),
        calculationFactor: body.calculationFactor,
        activeArticleCount: 0,
        isActive: true,
        etag: '"0000000000000001"',
      };
      vendors.push(created);
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    if (url === "/api/vendors") {
      return Promise.resolve(json(200, vendors));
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

async function openDialog() {
  await userEvent.click(await screen.findByRole("button", { name: t("vendors.add") }));
  return screen.getByRole("dialog", { name: t("vendors.form.addTitle") });
}

async function fill(dialog: HTMLElement, name: string, factor: string) {
  const nameField = within(dialog).getByRole("textbox", { name: t("vendors.form.name") });
  const factorField = within(dialog).getByRole("textbox", { name: t("vendors.form.factor") });
  await userEvent.clear(nameField);
  await userEvent.clear(factorField);
  if (name) await userEvent.type(nameField, name);
  if (factor) await userEvent.type(factorField, factor);
  return { nameField, factorField };
}

const save = (dialog: HTMLElement) =>
  within(dialog).getByRole("button", { name: t("vendors.form.save") });

/** The visible text of everything the field points to with aria-describedby. */
function description(field: HTMLElement) {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

describe("VendorsPage: add and list (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vendors = [];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the empty message and the add button when there are no vendors", async () => {
    renderPage();

    expect(await screen.findByText(t("vendors.empty"))).toBeTruthy();
    expect(screen.getByRole("heading", { level: 1, name: t("vendors.title") })).toBeTruthy();
    expect(screen.getByRole("button", { name: t("vendors.add") })).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("lists name and factor formatted with a decimal comma", async () => {
    vendors = [
      {
        id: "1",
        name: "Dekowelt GmbH",
        calculationFactor: 2.5,
        isActive: true,
        activeArticleCount: 0,
        etag: '"1"',
      },
      {
        id: "2",
        name: "Papierhaus",
        calculationFactor: 1,
        isActive: true,
        activeArticleCount: 0,
        etag: '"2"',
      },
    ];
    renderPage();

    const table = await screen.findByRole("table", { name: t("vendors.title") });
    const [, first, second] = within(table).getAllByRole("row") as [
      HTMLElement,
      HTMLElement,
      HTMLElement,
    ];
    expect(within(first).getByText("Dekowelt GmbH")).toBeTruthy();
    expect(within(first).getByText("2,50")).toBeTruthy();
    expect(within(second).getByText("Papierhaus")).toBeTruthy();
    expect(within(second).getByText("1,00")).toBeTruthy();
    expect(screen.queryByText(t("vendors.empty"))).toBeNull();
  });

  it("adds a vendor, closes the dialog, lists it and confirms in the live region", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));

    const dialog = await openDialog();
    await fill(dialog, "  Dekowelt GmbH ", "2,5");
    await userEvent.click(save(dialog));

    const row = await screen.findByRole("row", { name: /Dekowelt GmbH/ });
    expect(within(row).getByText("2,50")).toBeTruthy();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByRole("status").textContent).toContain(
      t("vendors.created", { name: "Dekowelt GmbH" }),
    );

    const [url, init] = posts()[0] as [string, RequestInit];
    expect(url).toBe("/api/vendors");
    expect(JSON.parse(init.body as string)).toEqual({
      name: expect.stringMatching(/^\s*Dekowelt GmbH\s*$/) as string,
      calculationFactor: 2.5,
    });
    expect((init.headers as Record<string, string>)["Content-Type"]).toBe("application/json");
  });

  it("accepts a decimal point as well as a comma", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    await fill(dialog, "Papierhaus", "2.5");
    await userEvent.click(save(dialog));

    await screen.findByRole("row", { name: /Papierhaus/ });
    expect(JSON.parse((posts()[0]![1] as RequestInit).body as string).calculationFactor).toBe(2.5);
  });

  it("moves focus to the Name field when the dialog opens", async () => {
    renderPage();
    const dialog = await openDialog();
    expect(document.activeElement).toBe(
      within(dialog).getByRole("textbox", { name: t("vendors.form.name") }),
    );
  });

  it("refuses an empty name with a German message, aria attributes and focus, saving nothing", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    const { nameField, factorField } = await fill(dialog, "", "2,5");

    await userEvent.click(save(dialog));

    expect(nameField.getAttribute("aria-invalid")).toBe("true");
    expect(description(nameField)).toContain(t("vendors.error.name.required"));
    expect(factorField.getAttribute("aria-invalid")).not.toBe("true");
    expect(document.activeElement).toBe(nameField);
    expect(factorField).toHaveProperty("value", "2,5");
    expect(posts()).toHaveLength(0);
    expect(screen.getByRole("dialog")).toBeTruthy();
  });

  it.each([
    ["0,8", "vendors.error.factor.outOfRange"],
    ["10", "vendors.error.factor.outOfRange"],
    ["2,555", "vendors.error.factor.tooManyDecimals"],
    ["abc", "vendors.error.factor.required"],
    ["", "vendors.error.factor.required"],
  ] as const)("refuses the factor %j with %s and keeps the entered values", async (factor, key) => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    const { nameField, factorField } = await fill(dialog, "Dekowelt GmbH", factor);

    await userEvent.click(save(dialog));

    expect(factorField.getAttribute("aria-invalid")).toBe("true");
    expect(description(factorField)).toContain(t(key));
    expect(document.activeElement).toBe(factorField);
    expect(nameField).toHaveProperty("value", "Dekowelt GmbH");
    expect(factorField).toHaveProperty("value", factor);
    expect(posts()).toHaveLength(0);
  });

  it("focuses the first invalid field when both fields are invalid", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    const { nameField, factorField } = await fill(dialog, "", "0,8");

    await userEvent.click(save(dialog));

    expect(nameField.getAttribute("aria-invalid")).toBe("true");
    expect(factorField.getAttribute("aria-invalid")).toBe("true");
    expect(document.activeElement).toBe(nameField);
  });

  it("shows a server 409 duplicate at the name field and keeps the values", async () => {
    vendors = [
      {
        id: "1",
        name: "Dekowelt GmbH",
        calculationFactor: 2.5,
        isActive: true,
        activeArticleCount: 0,
        etag: '"1"',
      },
    ];
    renderPage();
    await screen.findByRole("table");
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      Promise.resolve(
        init?.method === "POST"
          ? json(409, { status: 409, traceId: "t", errors: { name: ["duplicate"] } })
          : json(200, vendors),
      ),
    );

    const dialog = await openDialog();
    const { nameField, factorField } = await fill(dialog, "dekowelt gmbh", "3");
    await userEvent.click(save(dialog));

    await waitFor(() => expect(nameField.getAttribute("aria-invalid")).toBe("true"));
    expect(description(nameField)).toContain(t("vendors.error.name.duplicate"));
    expect(document.activeElement).toBe(nameField);
    expect(nameField).toHaveProperty("value", "dekowelt gmbh");
    expect(factorField).toHaveProperty("value", "3");
    expect(screen.getByRole("dialog")).toBeTruthy();
    expect(within(screen.getByRole("status")).queryByText(/wurde angelegt/)).toBeNull();
  });

  it("maps server validation codes on the factor field too", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    fetchMock.mockImplementation((_url: string, init?: RequestInit) =>
      Promise.resolve(
        init?.method === "POST"
          ? json(400, { status: 400, traceId: "t", errors: { calculationFactor: ["outOfRange"] } })
          : json(200, []),
      ),
    );

    const dialog = await openDialog();
    const { factorField } = await fill(dialog, "Dekowelt GmbH", "2,5");
    await userEvent.click(save(dialog));

    await waitFor(() => expect(factorField.getAttribute("aria-invalid")).toBe("true"));
    expect(description(factorField)).toContain(t("vendors.error.factor.outOfRange"));
  });

  it("saves nothing when cancelled and leaves the list unchanged", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    await fill(dialog, "Dekowelt GmbH", "2,5");

    await userEvent.click(within(dialog).getByRole("button", { name: t("vendors.form.cancel") }));

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(posts()).toHaveLength(0);
    expect(screen.getByText(t("vendors.empty"))).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole("button", { name: t("vendors.add") }));
  });

  it("starts with empty fields after a cancelled attempt", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const first = await openDialog();
    await fill(first, "Dekowelt GmbH", "2,5");
    await userEvent.click(within(first).getByRole("button", { name: t("vendors.form.cancel") }));

    const second = await openDialog();
    expect(within(second).getByRole("textbox", { name: t("vendors.form.name") })).toHaveProperty(
      "value",
      "",
    );
    expect(within(second).getByRole("textbox", { name: t("vendors.form.factor") })).toHaveProperty(
      "value",
      "",
    );
  });

  it("shows saveFailed after a network failure, keeps the values and allows a retry", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    const { nameField, factorField } = await fill(dialog, "Dekowelt GmbH", "2,5");
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "POST" ? Promise.reject(new TypeError("offline")) : defaultImpl(url, init),
    );

    await userEvent.click(save(dialog));

    expect(await within(dialog).findByText(t("vendors.saveFailed"))).toBeTruthy();
    expect(screen.getByRole("dialog")).toBeTruthy();
    expect(nameField).toHaveProperty("value", "Dekowelt GmbH");
    expect(factorField).toHaveProperty("value", "2,5");
    expect(save(dialog)).toHaveProperty("disabled", false);

    fetchMock.mockImplementation(defaultImpl);
    await userEvent.click(save(dialog));
    await screen.findByRole("row", { name: /Dekowelt GmbH/ });
  });

  it("disables Speichern and reads 'Wird gespeichert …' while saving", async () => {
    renderPage();
    await screen.findByText(t("vendors.empty"));
    const dialog = await openDialog();
    await fill(dialog, "Dekowelt GmbH", "2,5");
    const defaultImpl = fetchMock.getMockImplementation()!;
    let release!: () => void;
    const gate = new Promise<void>((resolve) => (release = resolve));
    fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
      if (init?.method === "POST") await gate;
      return defaultImpl(url, init);
    });

    await userEvent.click(save(dialog));

    const saving = await within(dialog).findByRole("button", { name: t("vendors.form.saving") });
    expect(saving).toHaveProperty("disabled", true);
    expect(within(dialog).queryByRole("button", { name: t("vendors.form.save") })).toBeNull();

    release();
    await screen.findByRole("row", { name: /Dekowelt GmbH/ });
    expect(posts()).toHaveLength(1);
  });

  it("has no axe violations on the page, with a list and with the dialog open", async () => {
    vendors = [
      {
        id: "1",
        name: "Dekowelt GmbH",
        calculationFactor: 2.5,
        isActive: true,
        activeArticleCount: 0,
        etag: '"1"',
      },
    ];
    const { container } = renderPage();
    await screen.findByRole("table");
    expect((await axe(container)).violations).toEqual([]);

    const dialog = await openDialog();
    expect((await axe(document.body)).violations).toEqual([]);

    await fill(dialog, "", "0,8");
    await userEvent.click(save(dialog));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations on the empty page", async () => {
    const { container } = renderPage();
    await screen.findByText(t("vendors.empty"));
    expect((await axe(container)).violations).toEqual([]);
  });
});
