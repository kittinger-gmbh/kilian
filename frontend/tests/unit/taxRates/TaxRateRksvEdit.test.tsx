import { MemoryRouter } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import TaxRatesPage from "../../../src/sections/admin/taxRates/TaxRatesPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";
import { chooseOption } from "../selectHelpers";

// Feature 012, extension of T053: the RKSV category of an existing rate is set or changed with
// PUT /api/tax-rates/{id}/rksv-category (If-Match), from the "RKSV-Kategorie ändern" row action of the list.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

interface Rate {
  id: string;
  percentage: number;
  isActive: boolean;
  proceedsAccountCount: number;
  etag: string;
  rksvCategory: string | null;
}

const NBSP = " ";
const fetchMock = vi.fn();
let rates: Rate[];
let version: number;
/** What the fake server answers to the next PUT instead of saving (an error status), once. */
let refuse: { status: number; body?: unknown } | null;

const json = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });

const makeRate = (id: string, percentage: number, rksvCategory: string | null): Rate => ({
  id,
  percentage,
  isActive: true,
  proceedsAccountCount: 0,
  etag: `"${id}-v1"`,
  rksvCategory,
});

const puts = () =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === "PUT");

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/tax-rates" && method === "GET") return Promise.resolve(json(200, rates));
    const match = /^\/api\/tax-rates\/([^/]+)\/rksv-category$/.exec(url);
    if (match && method === "PUT") {
      const target = rates.find((r) => r.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      if (refuse) {
        const answer = refuse;
        refuse = null;
        return Promise.resolve(
          json(answer.status, answer.body ?? { status: answer.status, traceId: "t" }),
        );
      }
      const ifMatch = (init?.headers as Record<string, string> | undefined)?.["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      target.rksvCategory = (
        JSON.parse(init!.body as string) as { rksvCategory: string | null }
      ).rksvCategory;
      target.etag = `"${target.id}-v${++version}"`;
      return Promise.resolve(json(200, target, { ETag: target.etag }));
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
          <TaxRatesPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const norm = (text: string | null) =>
  (text ?? "")
    .replace(/\u00a0/g, " ")
    .replace(/\s+/g, " ")
    .trim();
const pct = (value: string) => `${value}${NBSP}%`;
const rowOf = (value: string) => screen.getByRole("row", { name: new RegExp(`^${value}\\s%`) });
const editAction = (value: string) =>
  within(rowOf(value)).getByRole("button", {
    name: t("taxRates.action.rksv.label", { name: pct(value) }),
  });
const editDialog = (value: string) =>
  screen.getByRole("dialog", { name: t("taxRates.rksvForm.title", { name: pct(value) }) });
const select = (value: string) =>
  within(editDialog(value)).getByRole("combobox", {
    name: new RegExp(`^${t("taxRates.form.rksvCategory")}`),
  });
const save = (value: string) =>
  within(editDialog(value)).getByRole("button", { name: t("taxRates.form.save") });
const letterOf = (value: string) => within(rowOf(value)).getAllByRole("cell")[0]!.textContent;

describe("TaxRatesPage: set the RKSV category of an existing rate (feature 012)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    refuse = null;
    rates = [makeRate("a", 20, "normal"), makeRate("c", 7.5, null)];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers the action on every row", async () => {
    renderPage();
    await screen.findByRole("table");
    expect(editAction("20")).toBeTruthy();
    expect(editAction("7,5")).toBeTruthy();
  });

  it("opens a dialog with the current category chosen, or the placeholder while none is set", async () => {
    renderPage();
    await screen.findByRole("table");

    await userEvent.click(editAction("20"));
    expect(select("20").textContent).toContain(t("taxRates.rksv.A"));
    await userEvent.click(
      within(editDialog("20")).getByRole("button", { name: t("common.cancel") }),
    );
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

    await userEvent.click(editAction("7,5"));
    expect(select("7,5").textContent).toContain(t("taxRates.form.rksvCategoryChoose"));
  });

  it("saves the chosen category with If-Match, closes, confirms and shows the new letter", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("7,5"));
    await chooseOption(select("7,5"), t("taxRates.rksv.C"));
    await userEvent.click(save("7,5"));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const [url, init] = puts()[0]! as [string, RequestInit];
    expect(url).toBe("/api/tax-rates/c/rksv-category");
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"c-v1"');
    expect(JSON.parse(init.body as string)).toEqual({ rksvCategory: "reduced2" });
    expect(norm(screen.getByRole("status").textContent)).toContain(
      norm(t("taxRates.rksvUpdated", { name: pct("7,5") })),
    );
    await waitFor(() => expect(letterOf("7,5")).toBe("C"));
  });

  it("changes an existing category", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("20"));
    await chooseOption(select("20"), t("taxRates.rksv.E"));
    await userEvent.click(save("20"));

    await waitFor(() => expect(letterOf("20")).toBe("E"));
  });

  it("closes without a request when the category is not changed", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("20"));
    await userEvent.click(save("20"));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(puts()).toHaveLength(0);
  });

  it("asks for a choice while none is made and sends nothing", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("7,5"));
    await userEvent.click(save("7,5"));

    expect(select("7,5").getAttribute("aria-invalid")).toBe("true");
    expect(
      within(editDialog("7,5")).getByText(t("taxRates.error.rksvCategory.required")),
    ).toBeTruthy();
    expect(puts()).toHaveLength(0);
  });

  it("shows the server's refusal at the select and keeps the dialog open", async () => {
    refuse = {
      status: 400,
      body: { status: 400, traceId: "t", errors: { rksvCategory: ["invalidValue"] } },
    };
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("7,5"));
    await chooseOption(select("7,5"), t("taxRates.rksv.A"));
    await userEvent.click(save("7,5"));

    expect(
      await within(editDialog("7,5")).findByText(t("taxRates.error.rksvCategory.invalidValue")),
    ).toBeTruthy();
    expect(select("7,5").getAttribute("aria-invalid")).toBe("true");
  });

  it("says a concurrent change was made on 412, closes and reloads the list", async () => {
    refuse = { status: 412 };
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("7,5"));
    await chooseOption(select("7,5"), t("taxRates.rksv.A"));
    await userEvent.click(save("7,5"));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(norm(screen.getByRole("alert").textContent)).toContain(norm(t("taxRates.conflict")));
  });

  it("shows the gone message on 404", async () => {
    refuse = { status: 404 };
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("7,5"));
    await chooseOption(select("7,5"), t("taxRates.rksv.A"));
    await userEvent.click(save("7,5"));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(norm(screen.getByRole("alert").textContent)).toContain(norm(t("taxRates.gone")));
  });

  it("shows the save error on another failure and keeps the dialog", async () => {
    refuse = { status: 500 };
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("7,5"));
    await chooseOption(select("7,5"), t("taxRates.rksv.A"));
    await userEvent.click(save("7,5"));

    expect(await within(editDialog("7,5")).findByRole("alert")).toBeTruthy();
    expect(within(editDialog("7,5")).getByRole("alert").textContent).toBe(t("common.saveFailed"));
  });

  it("returns focus to the row action after closing", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("20"));
    await userEvent.click(
      within(editDialog("20")).getByRole("button", { name: t("common.cancel") }),
    );

    await waitFor(() => expect(document.activeElement).toBe(editAction("20")));
  });

  it("has no axe violations with the dialog open", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(editAction("20"));
    expect((await axe(editDialog("20"))).violations).toEqual([]);
  });
});
