import { MemoryRouter } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import ProceedsAccountsPage from "../../../src/sections/admin/proceedsAccounts/ProceedsAccountsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";
import { chooseMatching, chooseOption, optionTextsOf } from "../selectHelpers";

// Assumed contract (implemented by T058-T061), see contracts/ui-routes.md "Erlöskonten":
//   - `ProceedsAccountsPage` is the default export of sections/admin/proceedsAccounts/ProceedsAccountsPage.tsx,
//     rendered inside AuthContext + SessionContext + a router; it reaches the API through global `fetch`.
//   - Columns: Konto (link "4020 – Erlöse 20 %"), Steuersatz (badge when the rate is deactivated),
//     Kategorien (count), Aktionen. The add dialog loads the active tax rates (GET /api/tax-rates).
//   - Server errors: 409 `errors.accountNumber|name = ["duplicate"]`, `errors.taxRateId = ["inactive"]`,
//     409 `{ code: "inUse", count }`, 409 `{ code: "reactivationBlocked", blockedBy }`, 412 and 404.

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
}

interface Account {
  id: string;
  accountNumber: number;
  kind: "asset" | "proceeds";
  name: string;
  taxRate: { id: string; percentage: number; isActive: boolean };
  isActive: boolean;
  categoryCount: number;
  etag: string;
}

const NBSP = "\u00a0";
const fetchMock = vi.fn();
let rates: Rate[];
let accounts: Account[];
let version: number;

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const rate = (id: string, percentage: number, isActive = true): Rate => ({
  id,
  percentage,
  isActive,
  proceedsAccountCount: 0,
  etag: `"${id}-v1"`,
});

const makeAccount = (
  id: string,
  accountNumber: number,
  name: string,
  taxRate: Rate,
  isActive = true,
  categoryCount = 0,
): Account => ({
  id,
  accountNumber,
  kind: "proceeds",
  name,
  taxRate: { id: taxRate.id, percentage: taxRate.percentage, isActive: taxRate.isActive },
  isActive,
  categoryCount,
  etag: `"${id}-v1"`,
});

const calls = (method: string, prefix = "/api/proceeds-accounts") =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      String(url).startsWith(prefix) &&
      ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );
const bodyOf = (call: unknown[]) => JSON.parse((call[1] as RequestInit).body as string);

const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

/** Fake server: tax rates (list), accounts (list, get, create, rename, active, delete). */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/tax-rates" && method === "GET") return Promise.resolve(json(200, rates));
    if (url === "/api/proceeds-accounts" && method === "GET")
      return Promise.resolve(json(200, accounts));
    if (url === "/api/proceeds-accounts" && method === "POST") {
      const input = JSON.parse(init!.body as string) as {
        accountNumber: number;
        name: string;
        taxRateId: string;
      };
      if (accounts.some((a) => a.accountNumber === input.accountNumber)) {
        return Promise.resolve(
          json(409, { status: 409, traceId: "t", errors: { accountNumber: ["duplicate"] } }),
        );
      }
      if (accounts.some((a) => sameName(a.name, input.name))) {
        return Promise.resolve(
          json(409, { status: 409, traceId: "t", errors: { name: ["duplicate"] } }),
        );
      }
      const chosen = rates.find((r) => r.id === input.taxRateId);
      if (!chosen || !chosen.isActive) {
        return Promise.resolve(
          json(409, { status: 409, traceId: "t", errors: { taxRateId: ["inactive"] } }),
        );
      }
      const created = makeAccount(
        `new-${accounts.length}`,
        input.accountNumber,
        input.name.trim(),
        chosen,
      );
      accounts = [...accounts, created].sort((a, b) => a.accountNumber - b.accountNumber);
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    const match = /^\/api\/proceeds-accounts\/([^/]+)(\/active)?$/.exec(url);
    if (match) {
      const target = accounts.find((a) => a.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      if (method === "GET") return Promise.resolve(json(200, target, { ETag: target.etag }));
      const ifMatch = (init?.headers as Record<string, string> | undefined)?.["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      if (method === "PUT" && match[2]) {
        const next = (JSON.parse(init!.body as string) as { isActive: boolean }).isActive;
        const current = rates.find((r) => r.id === target.taxRate.id)!;
        if (next && !current.isActive) {
          return Promise.resolve(
            json(409, {
              status: 409,
              traceId: "t",
              code: "reactivationBlocked",
              blockedBy: {
                type: "taxRate",
                id: current.id,
                label: `${current.percentage}${NBSP}%`,
              },
            }),
          );
        }
        target.isActive = next;
        target.etag = `"${target.id}-v${++version}"`;
        return Promise.resolve(json(200, target, { ETag: target.etag }));
      }
      if (method === "PUT") {
        const input = JSON.parse(init!.body as string) as { name: string };
        if (accounts.some((a) => a !== target && sameName(a.name, input.name))) {
          return Promise.resolve(
            json(409, { status: 409, traceId: "t", errors: { name: ["duplicate"] } }),
          );
        }
        target.name = input.name.trim();
        target.etag = `"${target.id}-v${++version}"`;
        return Promise.resolve(json(200, target, { ETag: target.etag }));
      }
      if (method === "DELETE") {
        if (target.categoryCount > 0) {
          return Promise.resolve(
            json(409, { status: 409, traceId: "t", code: "inUse", count: target.categoryCount }),
          );
        }
        accounts = accounts.filter((a) => a !== target);
        return Promise.resolve(new Response(null, { status: 204 }));
      }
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
          <ProceedsAccountsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const label = (number: number, name: string) => `${number} – ${name}`;
const pct = (value: string) => `${value}${NBSP}%`;
const toggle = () => screen.findByRole("switch", { name: t("common.showInactive") });
const addButton = () => screen.findByRole("button", { name: t("proceedsAccounts.add") });
const row = (number: number) => screen.getByRole("row", { name: new RegExp(`^${number} –`) });
const rowAction = (
  key: "edit" | "deactivate" | "reactivate" | "delete",
  number: number,
  name: string,
) =>
  screen.getByRole("button", {
    name: t(`proceedsAccounts.action.${key}.label`, { name: label(number, name) }),
  });
const alertDialog = () => screen.findByRole("alertdialog");
const confirmWith = async (kind: "deactivate" | "reactivate" | "delete") => {
  const dlg = await alertDialog();
  await userEvent.click(
    within(dlg).getByRole("button", { name: t(`proceedsAccounts.${kind}.confirm`) }),
  );
};
const addDialog = () => screen.getByRole("dialog", { name: t("proceedsAccounts.form.addTitle") });
const editDialog = () =>
  screen.findByRole("dialog", { name: t("proceedsAccounts.form.editTitle") });
const numberField = () =>
  within(addDialog()).getByRole("textbox", { name: t("proceedsAccounts.form.number") });
const nameField = (dialog: HTMLElement = addDialog()) =>
  within(dialog).getByRole("textbox", { name: t("proceedsAccounts.form.name") });
const rateField = () =>
  within(addDialog()).getByRole("combobox", {
    name: new RegExp(`^${t("proceedsAccounts.form.taxRate")}`),
  });
const save = (dialog: HTMLElement = addDialog()) =>
  userEvent.click(within(dialog).getByRole("button", { name: t("proceedsAccounts.form.save") }));
const normalise = (text: string | null) => (text ?? "").replace(/\u00a0/g, " ");

/** The visible text of everything the field points to with aria-describedby. */
function description(el: HTMLElement) {
  return (el.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

async function fillAdd(number: string, name: string, rateText?: string) {
  await userEvent.click(await addButton());
  if (number) await userEvent.type(numberField(), number);
  if (name) await userEvent.type(nameField(), name);
  if (rateText) await chooseOption(rateField(), rateText);
}

describe("ProceedsAccountsPage (US2)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    const r20 = rate("r20", 20);
    const r10 = rate("r10", 10);
    const r75 = rate("r75", 7.5);
    const r13 = rate("r13", 13, false);
    rates = [r20, r10, r75, r13];
    accounts = [
      makeAccount("a0", 4000, "Sonstige Erlöse", r75),
      makeAccount("a1", 4010, "Erlöse 10 %", r10, true, 1),
      makeAccount("a2", 4020, "Erlöse 20 %", r20, true, 3),
      makeAccount("a3", 4030, "Erlöse 13 % alt", r13, false),
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists accounts with the four columns, links and the tax rate cell", async () => {
    renderPage();
    await screen.findByRole("table");
    expect(
      screen.getByRole("heading", { level: 1, name: t("proceedsAccounts.title") }),
    ).toBeTruthy();
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      t("proceedsAccounts.column.account"),
      t("accounts.col.type"),
      t("proceedsAccounts.column.taxRate"),
      t("proceedsAccounts.column.categories"),
      t("common.column.actions"),
    ]);
    const r = row(4020);
    const link = within(r).getByRole("link");
    expect(link.textContent).toBe("4020 – Erlöse 20 %");
    expect(link.getAttribute("href")).toBe("/admin/konten/a2");
    const cells = within(r).getAllByRole("cell");
    expect(cells[0]!.textContent).toBe(t("accounts.type.proceeds"));
    expect(cells[1]!.textContent).toBe(pct("20"));
    expect(cells[2]!.textContent).toBe("3");
    expect(cells[2]!.className).toMatch(/numeric/);
    // Sorted by number as delivered; the deactivated account is hidden.
    expect(screen.queryByRole("link", { name: /4030/ })).toBeNull();
  });

  it("shows the empty state", async () => {
    accounts = [];
    renderPage();
    expect(await screen.findByText(t("proceedsAccounts.empty"))).toBeTruthy();
  });

  it("badges a deactivated tax rate in the rate column", async () => {
    renderPage();
    await userEvent.click(await toggle());
    const r = await screen.findByRole("row", { name: /^4030 –/ });
    const rateCell = within(r).getAllByRole("cell")[1]!;
    expect(rateCell.textContent).toContain(pct("13"));
    expect(within(rateCell).getByText(t("common.status.inactive"))).toBeTruthy();
    // The account itself is deactivated too: one badge in the name cell.
    expect(
      within(within(r).getByRole("rowheader")).getByText(t("common.status.inactive")),
    ).toBeTruthy();
    expect(within(row(4020)).queryByText(t("common.status.inactive"))).toBeNull();
  });

  it("searches by number or by name, case-insensitive", async () => {
    renderPage();
    await screen.findByRole("table");
    const search = screen.getByRole("searchbox", { name: t("proceedsAccounts.search.label") });
    expect(search.getAttribute("placeholder")).toBe("Nummer oder Name suchen");

    await userEvent.type(search, "4010");
    expect(screen.getByRole("link", { name: "4010 – Erlöse 10 %" })).toBeTruthy();
    expect(screen.queryByRole("link", { name: /4020/ })).toBeNull();

    await userEvent.clear(search);
    await userEvent.type(search, "sonstige");
    expect(screen.getByRole("link", { name: "4000 – Sonstige Erlöse" })).toBeTruthy();
    expect(screen.queryByRole("link", { name: /4010/ })).toBeNull();

    await userEvent.clear(search);
    await userEvent.type(search, "zzz");
    expect(await screen.findByText(t("proceedsAccounts.noResults"))).toBeTruthy();
  });

  it("keeps adding possible without an active tax rate; a proceeds number then explains the missing rate", async () => {
    rates = rates.map((r) => ({ ...r, isActive: false }));
    renderPage();
    const add = await addButton();
    await screen.findByRole("table");
    expect(add.getAttribute("aria-disabled")).toBeNull();
    await userEvent.click(add);
    await userEvent.type(numberField(), "4040");
    const link = await screen.findByRole("link", { name: t("proceedsAccounts.toTaxRates") });
    expect(link.getAttribute("href")).toBe("/admin/steuersaetze");
    expect(screen.getByText(t("proceedsAccounts.needTaxRate"))).toBeTruthy();
  });

  it("does not show the hint while an active tax rate exists", async () => {
    renderPage();
    const add = await addButton();
    await screen.findByRole("table");
    expect(add.getAttribute("aria-disabled")).toBeNull();
    expect(screen.queryByRole("link", { name: t("proceedsAccounts.toTaxRates") })).toBeNull();
  });

  describe("add dialog", () => {
    it("offers only active rates, highest first, without a preselection", async () => {
      renderPage();
      await userEvent.click(await addButton());
      expect(document.activeElement).toBe(numberField());
      // The tax rate select appears for a proceeds number only.
      expect(screen.queryByRole("combobox", { name: /^Steuersatz/ })).toBeNull();
      await userEvent.type(numberField(), "4040");
      await waitFor(async () => expect((await optionTextsOf(rateField())).length).toBe(3));
      const options = (await optionTextsOf(rateField())).map(normalise);
      expect(options).toEqual(["20 %", "10 %", "7,5 %"]);
      expect(rateField().textContent).toBe(t("proceedsAccounts.form.taxRateChoose"));
      expect(screen.queryByRole("option", { name: /13/ })).toBeNull();
      expect(numberField().getAttribute("inputmode")).toBe("numeric");
      expect(description(numberField())).toContain(t("proceedsAccounts.form.numberHint"));
    });

    it.each(["", "abc", "400", "40200", "3999", "5000", "4 020", "4020.5"])(
      "refuses the number %j at the field before sending",
      async (input) => {
        renderPage();
        await fillAdd(input, "Neu");
        await save();
        expect(numberField().getAttribute("aria-invalid")).toBe("true");
        // Four digits outside both ranges name the ranges; anything else the format.
        expect(description(numberField())).toContain(
          t(/^\d{4}$/.test(input) ? "accounts.range" : "proceedsAccounts.error.number"),
        );
        expect((numberField() as HTMLInputElement).value).toBe(input);
        expect(document.activeElement).toBe(numberField());
        expect(calls("POST")).toHaveLength(0);
      },
    );

    it("refuses an empty name and a missing tax rate at their fields", async () => {
      renderPage();
      await fillAdd("4040", "");
      await save();
      expect(nameField().getAttribute("aria-invalid")).toBe("true");
      expect(description(nameField())).toContain(t("proceedsAccounts.error.name.required"));
      expect(document.activeElement).toBe(nameField());

      await userEvent.type(nameField(), "Neu");
      await save();
      expect(rateField().getAttribute("aria-invalid")).toBe("true");
      expect(description(rateField())).toContain(t("proceedsAccounts.error.taxRate.required"));
      expect(calls("POST")).toHaveLength(0);
    });

    it("sends number, name and tax rate, confirms and lists the new account", async () => {
      renderPage();
      await fillAdd("4040", "  Erlöse 7,5 %  ");
      await waitFor(async () => expect((await optionTextsOf(rateField())).length).toBe(3));
      await chooseMatching(rateField(), /7,5/);
      await save();

      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      expect(bodyOf(calls("POST")[0]!)).toEqual({
        accountNumber: 4040,
        name: "Erlöse 7,5 %",
        taxRateId: "r75",
      });
      expect(normalise(screen.getByRole("status").textContent)).toContain(
        t("proceedsAccounts.created", { name: label(4040, "Erlöse 7,5 %") }),
      );
      expect(await screen.findByRole("link", { name: "4040 – Erlöse 7,5 %" })).toBeTruthy();
    });

    it("shows a duplicate number and a duplicate name at their fields", async () => {
      renderPage();
      await fillAdd("4020", "Anders");
      await waitFor(async () => expect((await optionTextsOf(rateField())).length).toBe(3));
      await chooseMatching(rateField(), /^20/);
      await save();
      await waitFor(() =>
        expect(description(numberField())).toContain(t("proceedsAccounts.error.number.duplicate")),
      );
      expect(numberField().getAttribute("aria-invalid")).toBe("true");
      expect(addDialog()).toBeTruthy();

      await userEvent.clear(numberField());
      await userEvent.type(numberField(), "4041");
      await userEvent.clear(nameField());
      await userEvent.type(nameField(), " erlöse 20 % ");
      await save();
      await waitFor(() =>
        expect(description(nameField())).toContain(t("proceedsAccounts.error.name.duplicate")),
      );
      expect(nameField().getAttribute("aria-invalid")).toBe("true");
    });

    it("explains an inactive tax rate at the select and reloads the options", async () => {
      renderPage();
      await fillAdd("4041", "Neu");
      await waitFor(async () => expect((await optionTextsOf(rateField())).length).toBe(3));
      await chooseMatching(rateField(), /^10/);
      rates.find((r) => r.id === "r10")!.isActive = false;
      const before = calls("GET", "/api/tax-rates").length;
      await save();

      await waitFor(() =>
        expect(description(rateField())).toContain(t("proceedsAccounts.error.taxRate.inactive")),
      );
      expect(rateField().getAttribute("aria-invalid")).toBe("true");
      await waitFor(() => expect(calls("GET", "/api/tax-rates").length).toBeGreaterThan(before));
      await waitFor(async () =>
        expect((await optionTextsOf(rateField())).map(normalise)).toEqual(["20 %", "7,5 %"]),
      );
      expect(rateField().textContent).toBe(t("proceedsAccounts.form.taxRateChoose"));
    });
  });

  describe("edit dialog", () => {
    it("shows number and tax rate as read-only text with the note and edits only the name", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("edit", 4020, "Erlöse 20 %"));
      const dlg = await editDialog();
      const name = await waitFor(() => nameField(dlg));
      expect((name as HTMLInputElement).value).toBe("Erlöse 20 %");
      expect(within(dlg).getAllByRole("textbox")).toHaveLength(1);
      expect(within(dlg).queryByRole("combobox")).toBeNull();
      expect(dlg.textContent).toContain("4020");
      expect(normalise(dlg.textContent)).toContain("20 %");
      expect(dlg.textContent).toContain(t("proceedsAccounts.form.readOnlyNote"));
      expect(document.activeElement).toBe(name);

      await userEvent.clear(name);
      await userEvent.type(name, "Erlöse 20 % neu");
      await save(dlg);

      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      const [url, init] = calls("PUT")[0] as [string, RequestInit];
      expect(url).toBe("/api/proceeds-accounts/a2");
      expect(JSON.parse(init.body as string)).toEqual({ name: "Erlöse 20 % neu" });
      expect((init.headers as Record<string, string>)["If-Match"]).toBe('"a2-v1"');
      expect(normalise(screen.getByRole("status").textContent)).toContain(
        t("proceedsAccounts.saved", { name: label(4020, "Erlöse 20 % neu") }),
      );
      expect(await screen.findByRole("link", { name: "4020 – Erlöse 20 % neu" })).toBeTruthy();
    });

    it("shows a duplicate name at the field", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("edit", 4020, "Erlöse 20 %"));
      const dlg = await editDialog();
      const name = await waitFor(() => nameField(dlg));
      await userEvent.clear(name);
      await userEvent.type(name, "Erlöse 10 %");
      await save(dlg);
      await waitFor(() =>
        expect(description(name)).toContain(t("proceedsAccounts.error.name.duplicate")),
      );
    });

    it("re-reads on 412 and shows the conflict text with the current values", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("edit", 4020, "Erlöse 20 %"));
      const dlg = await editDialog();
      const name = await waitFor(() => nameField(dlg));
      accounts.find((a) => a.id === "a2")!.etag = '"a2-v9"';
      accounts.find((a) => a.id === "a2")!.name = "Anderswo geändert";
      await userEvent.clear(name);
      await userEvent.type(name, "Mein Name");
      await save(dlg);
      await waitFor(() =>
        expect(within(dlg).getByRole("alert").textContent).toContain(
          t("proceedsAccounts.conflict"),
        ),
      );
      expect((nameField(dlg) as HTMLInputElement).value).toBe("Anderswo geändert");
    });
  });

  describe("status changes and delete", () => {
    it("deactivates with the Kategorien count sentence and If-Match", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("deactivate", 4020, "Erlöse 20 %"));
      const dlg = await alertDialog();
      expect(normalise(within(dlg).getByRole("heading").textContent)).toBe(
        t("proceedsAccounts.deactivate.title", { name: label(4020, "Erlöse 20 %") }),
      );
      expect(dlg.textContent).toContain(t("proceedsAccounts.deactivate.body"));
      expect(dlg.textContent).toContain(
        t("proceedsAccounts.deactivate.usedBy.other", { count: 3 }),
      );
      expect(calls("PUT")).toHaveLength(0);
      await confirmWith("deactivate");

      await waitFor(() =>
        expect(normalise(screen.getByRole("status").textContent)).toContain(
          t("proceedsAccounts.deactivated", { name: label(4020, "Erlöse 20 %") }),
        ),
      );
      const [url, init] = calls("PUT")[0] as [string, RequestInit];
      expect(url).toBe("/api/proceeds-accounts/a2/active");
      expect(JSON.parse(init.body as string)).toEqual({ isActive: false });
      expect((init.headers as Record<string, string>)["If-Match"]).toBe('"a2-v1"');
      expect(screen.queryByRole("link", { name: /4020/ })).toBeNull();
    });

    it("uses the singular for one category and omits the sentence for none", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("deactivate", 4010, "Erlöse 10 %"));
      expect((await alertDialog()).textContent).toContain(
        t("proceedsAccounts.deactivate.usedBy.one"),
      );
      await userEvent.click(
        within(await alertDialog()).getByRole("button", { name: t("common.cancel") }),
      );
      await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());

      await userEvent.click(rowAction("deactivate", 4000, "Sonstige Erlöse"));
      const dlg = await alertDialog();
      expect(dlg.textContent).toContain(t("proceedsAccounts.deactivate.body"));
      expect(dlg.textContent).not.toContain("behält");
      expect(dlg.textContent).not.toContain("behalten");
    });

    it("reactivates an account whose tax rate is active", async () => {
      accounts.find((a) => a.id === "a0")!.isActive = false;
      renderPage();
      await userEvent.click(await toggle());
      await screen.findByRole("row", { name: /^4000 –/ });
      await userEvent.click(rowAction("reactivate", 4000, "Sonstige Erlöse"));
      expect((await alertDialog()).textContent).toContain(t("proceedsAccounts.reactivate.body"));
      await confirmWith("reactivate");
      await waitFor(() =>
        expect(normalise(screen.getByRole("status").textContent)).toContain(
          t("proceedsAccounts.reactivated", { name: label(4000, "Sonstige Erlöse") }),
        ),
      );
      expect(bodyOf(calls("PUT")[0]!)).toEqual({ isActive: true });
    });

    it("explains reactivationBlocked with a link to the rate, in the error tone", async () => {
      renderPage();
      await userEvent.click(await toggle());
      await screen.findByRole("row", { name: /^4030 –/ });
      await userEvent.click(rowAction("reactivate", 4030, "Erlöse 13 % alt"));
      await confirmWith("reactivate");

      const alert = await screen.findByRole("alert");
      await waitFor(() =>
        expect(normalise(alert.textContent)).toContain(
          normalise(
            `${t("proceedsAccounts.reactivationBlocked.before")}13 %${t("proceedsAccounts.reactivationBlocked.after")}`,
          ),
        ),
      );
      const link = within(alert).getByRole("link");
      expect(normalise(link.textContent)).toBe("13 %");
      expect(link.getAttribute("href")).toBe("/admin/steuersaetze/r13");
      expect(screen.queryByRole("alertdialog")).toBeNull();
      expect(screen.getByRole("link", { name: /4030/ })).toBeTruthy();
    });

    it("names the account in the delete confirmation and deletes", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("delete", 4000, "Sonstige Erlöse"));
      const dlg = await alertDialog();
      expect(dlg.textContent).toContain("4000 – Sonstige Erlöse");
      expect(dlg.textContent).toContain(t("proceedsAccounts.delete.body"));
      await confirmWith("delete");
      await waitFor(() =>
        expect(normalise(screen.getByRole("status").textContent)).toContain(
          t("proceedsAccounts.deleted", { name: label(4000, "Sonstige Erlöse") }),
        ),
      );
      expect(screen.queryByRole("link", { name: /4000/ })).toBeNull();
    });

    it("explains inUse in the status bar and keeps the row", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("delete", 4020, "Erlöse 20 %"));
      await confirmWith("delete");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(
          t("proceedsAccounts.inUse.other", { count: 3 }),
        ),
      );
      expect(screen.getByRole("link", { name: /4020/ })).toBeTruthy();
    });

    it("shows the conflict warning on 412 and gone on 404, refreshing the list", async () => {
      renderPage();
      await screen.findByRole("table");
      accounts.find((a) => a.id === "a1")!.etag = '"a1-v9"';
      await userEvent.click(rowAction("deactivate", 4010, "Erlöse 10 %"));
      await confirmWith("deactivate");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(t("proceedsAccounts.conflict")),
      );

      accounts = accounts.filter((a) => a.id !== "a0");
      await userEvent.click(rowAction("delete", 4000, "Sonstige Erlöse"));
      await confirmWith("delete");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(t("proceedsAccounts.gone")),
      );
      await waitFor(() => expect(screen.queryByRole("link", { name: /4000/ })).toBeNull());
    });
  });

  it("has no axe violations in the list, the add dialog, the edit dialog and a confirmation", async () => {
    const { container } = renderPage();
    await screen.findByRole("table");
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(await addButton());
    await userEvent.type(numberField(), "4040");
    await waitFor(async () => expect((await optionTextsOf(rateField())).length).toBe(3));
    expect((await axe(container)).violations).toEqual([]);
    await userEvent.click(within(addDialog()).getByRole("button", { name: t("common.cancel") }));

    await userEvent.click(rowAction("edit", 4020, "Erlöse 20 %"));
    const dlg = await editDialog();
    await waitFor(() => nameField(dlg));
    expect((await axe(container)).violations).toEqual([]);
    await userEvent.click(within(dlg).getByRole("button", { name: t("common.cancel") }));

    await userEvent.click(rowAction("delete", 4000, "Sonstige Erlöse"));
    await alertDialog();
    expect((await axe(container)).violations).toEqual([]);
  });
});
