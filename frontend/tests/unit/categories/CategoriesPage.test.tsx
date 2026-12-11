import { MemoryRouter } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import CategoriesPage from "../../../src/sections/admin/categories/CategoriesPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Assumed contract (implemented by T078-T082), see contracts/ui-routes.md "Kategorien":
//   - `CategoriesPage` is the default export of sections/admin/categories/CategoriesPage.tsx, rendered
//     inside AuthContext + SessionContext + a router; it reaches the API through global `fetch`:
//     GET /api/categories (flat list in tree order), GET /api/categories/{id} (edit dialog),
//     GET /api/proceeds-accounts (options), POST, PUT (If-Match) and DELETE (If-Match).
//   - Parent rows are `<tr id="category-row-{id}">`; subcategory rows carry `data-parent="{parentId}"`.
//   - Server errors: 409 `errors.name = ["duplicate"]`, `errors.proceedsAccountId = ["inactive"]`,
//     `errors.parentId = ["inactive"]`, 409 `{ code: "inUse", count }`.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

interface Acc {
  id: string;
  accountNumber: number;
  kind: "asset" | "proceeds";
  name: string;
  isActive: boolean;
}
interface Cat {
  id: string;
  name: string;
  displayName: string;
  parentId: string | null;
  proceedsAccount: Acc;
  isActive: boolean;
  isLeaf: boolean;
  subcategoryCount: number;
  etag: string;
  activeArticleCount: number;
}

const fetchMock = vi.fn();
let accounts: Acc[];
let categories: Cat[];
let nextError: { status: number; body: unknown } | null;

const json = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
const problem = (status: number, extra: Record<string, unknown>) =>
  json(status, { status, traceId: "t", ...extra });

const acc = (id: string, accountNumber: number, name: string, isActive = true): Acc => ({
  id,
  accountNumber,
  kind: "proceeds",
  name,
  isActive,
});

function cat(
  id: string,
  name: string,
  account: Acc,
  opts: { parent?: Cat; isActive?: boolean; subs?: number; articles?: number } = {},
): Cat {
  return {
    id,
    name,
    displayName: opts.parent ? `${opts.parent.name} | ${name}` : name,
    parentId: opts.parent?.id ?? null,
    proceedsAccount: account,
    isActive: opts.isActive ?? true,
    isLeaf: (opts.subs ?? 0) === 0,
    subcategoryCount: opts.subs ?? 0,
    etag: `"${id}-v1"`,
    activeArticleCount: opts.articles ?? 0,
  };
}

const calls = (method: string, prefix = "/api/categories") =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      String(url).startsWith(prefix) &&
      ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );
const bodyOf = (call: unknown[]) => JSON.parse((call[1] as RequestInit).body as string);

/** Fake server: accounts (list), categories (list, get, create, update, delete). */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/proceeds-accounts" && method === "GET")
      return Promise.resolve(json(200, accounts));
    if (url === "/api/categories" && method === "GET")
      return Promise.resolve(json(200, categories));
    if (nextError && (method === "POST" || method === "PUT" || method === "DELETE")) {
      const error = nextError;
      nextError = null;
      return Promise.resolve(problem(error.status, error.body as Record<string, unknown>));
    }
    if (url === "/api/categories" && method === "POST") {
      const input = JSON.parse(init!.body as string) as {
        name: string;
        proceedsAccountId: string;
        parentId?: string;
      };
      const parent = categories.find((c) => c.id === input.parentId);
      const created = cat(
        `new-${categories.length}`,
        input.name,
        accounts.find((a) => a.id === input.proceedsAccountId)!,
        { parent },
      );
      categories = [...categories, created];
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    const match = /^\/api\/categories\/([^/]+)$/.exec(url);
    if (match) {
      const target = categories.find((c) => c.id === match[1]);
      if (!target) return Promise.resolve(problem(404, {}));
      if (method === "GET") {
        const parent = categories.find((c) => c.id === target.parentId);
        return Promise.resolve(
          json(
            200,
            {
              ...target,
              parent: parent
                ? { id: parent.id, displayName: parent.displayName, isActive: parent.isActive }
                : null,
              subcategories: [],
            },
            { ETag: target.etag },
          ),
        );
      }
      const ifMatch = (init?.headers as Record<string, string> | undefined)?.["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(problem(412, {}));
      if (method === "PUT") {
        const input = JSON.parse(init!.body as string) as {
          name: string;
          proceedsAccountId: string;
        };
        target.name = input.name;
        target.proceedsAccount = accounts.find((a) => a.id === input.proceedsAccountId)!;
        target.etag = `"${target.id}-v2"`;
        return Promise.resolve(json(200, target, { ETag: target.etag }));
      }
      if (method === "DELETE") {
        if (target.subcategoryCount > 0) {
          return Promise.resolve(problem(409, { code: "inUse", count: target.subcategoryCount }));
        }
        categories = categories.filter((c) => c !== target);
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
          <CategoriesPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const addButton = () => screen.findByRole("button", { name: t("categories.add") });
const rowOf = (id: string) => document.getElementById(`category-row-${id}`)!;
const toggleOf = (name: string, expanded: boolean) =>
  screen.getByRole("button", {
    name: t(expanded ? "categories.collapse" : "categories.expand", { name }),
  });
const action = (key: "edit" | "addSub" | "delete", name: string) =>
  screen.getByRole("button", { name: t(`categories.action.${key}.label`, { name }) });
const alertDialog = () => screen.findByRole("alertdialog");
const dialogByTitle = (title: string) => screen.findByRole("dialog", { name: title });
const nameField = (dlg: HTMLElement) =>
  within(dlg).getByRole("textbox", { name: t("categories.form.name") });
const accountField = (dlg: HTMLElement) =>
  within(dlg).getByRole("combobox", { name: new RegExp(`^${t("categories.form.account")}`) });
const save = (dlg: HTMLElement) =>
  userEvent.click(within(dlg).getByRole("button", { name: t("categories.form.save") }));
const visibleNames = () =>
  Array.from(document.querySelectorAll("tbody tr")).map((tr) => tr.id.replace("category-row-", ""));
const description = (el: HTMLElement) =>
  (el.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");

describe("CategoriesPage (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    nextError = null;
    const alt = acc("a10", 4010, "Alt", false);
    const e20 = acc("a20", 4020, "Erlöse 20 %");
    const e10 = acc("a30", 4030, "Erlöse 10 %");
    accounts = [alt, e20, e10];
    const deko = cat("deko", "Deko", alt);
    const weihnachten = cat("weih", "Weihnachten", e20, { subs: 2 });
    const ostern = cat("ost", "Ostern", e20, { isActive: false, subs: 1 });
    categories = [
      deko,
      cat("wk", "Kerzen", e20, { parent: weihnachten }),
      cat("wg", "Kugeln", alt, { parent: weihnachten }),
      ostern,
      cat("oe", "Eier", e20, { parent: ostern, isActive: false }),
      weihnachten,
    ];
    // Server order: top-level by name, each followed by its subcategories.
    categories = [deko, ostern, categories[4]!, weihnachten, categories[1]!, categories[2]!];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists the tree: subcategories follow their parent, indented with hidden parent text", async () => {
    renderPage();
    await screen.findByRole("table");
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      t("categories.column.name"),
      t("categories.column.account"),
      t("categories.column.activeArticles"),
      t("common.column.actions"),
    ]);
    // Deactivated Ostern (with its subcategory) is hidden; the order is the server's.
    expect(visibleNames()).toEqual(["deko", "weih", "wk", "wg"]);
    expect(rowOf("wk").getAttribute("data-parent")).toBe("weih");
    expect(rowOf("weih").hasAttribute("data-parent")).toBe(false);
    // The accessible name of a subcategory includes its parent.
    expect(
      screen.getByRole("link", { name: /^Kerzen\s*, Unterkategorie von Weihnachten$/ }),
    ).toBeTruthy();
    expect(screen.getByRole("link", { name: "Weihnachten" }).getAttribute("href")).toBe(
      "/admin/kategorien/weih",
    );
    expect(within(rowOf("wk")).getAllByRole("cell")[0]!.textContent).toBe("4020 – Erlöse 20 %");
  });

  it("shows the Aktive Artikel column between Erlöskonto and Aktionen; parents show the sum", async () => {
    const counts: Record<string, number> = { deko: 5, wk: 2, wg: 1, weih: 3 };
    categories = categories.map((c) => ({ ...c, activeArticleCount: counts[c.id] ?? 0 }));
    renderPage();
    await screen.findByRole("table");

    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      t("categories.column.name"),
      t("categories.column.account"),
      t("categories.column.activeArticles"),
      t("common.column.actions"),
    ]);
    // Cells: account, active articles, actions (the name is the row header).
    const countCell = (id: string) => within(rowOf(id)).getAllByRole("cell")[1]!;
    expect(countCell("deko").textContent).toBe("5");
    expect(countCell("weih").textContent).toBe("3");
    expect(countCell("wk").textContent).toBe("2");
    expect(countCell("wk").className).toMatch(/numeric/);
    expect(countCell("wk").getAttribute("data-label")).toBe(t("categories.column.activeArticles"));
  });

  it("badges a deactivated account and the parents, but not leaves or subcategories", async () => {
    renderPage();
    await screen.findByRole("table");
    expect(within(rowOf("weih")).getByText(t("categories.notSelectable"))).toBeTruthy();
    expect(within(rowOf("deko")).queryByText(t("categories.notSelectable"))).toBeNull();
    expect(within(rowOf("wk")).queryByText(t("categories.notSelectable"))).toBeNull();
    // Deko and Kugeln use the deactivated account 4010.
    expect(within(rowOf("deko")).getByText(t("common.status.inactive"))).toBeTruthy();
    expect(within(rowOf("wg")).getByText(t("common.status.inactive"))).toBeTruthy();
    expect(within(rowOf("wk")).queryByText(t("common.status.inactive"))).toBeNull();
  });

  it("offers 'Unterkategorie hinzufügen' only on top-level rows", async () => {
    renderPage();
    await screen.findByRole("table");
    expect(action("addSub", "Weihnachten")).toBeTruthy();
    expect(action("addSub", "Deko")).toBeTruthy();
    expect(
      screen.queryByRole("button", {
        name: t("categories.action.addSub.label", { name: "Weihnachten | Kerzen" }),
      }),
    ).toBeNull();
    expect(screen.getAllByRole("button", { name: /Unterkategorie zu .* hinzufügen/ })).toHaveLength(
      2,
    );
  });

  describe("expand and collapse", () => {
    it("toggles a parent with aria-expanded, aria-controls and the collapsed count", async () => {
      renderPage();
      await screen.findByRole("table");
      const toggle = toggleOf("Weihnachten", true);
      expect(toggle.getAttribute("aria-expanded")).toBe("true");
      expect(toggle.getAttribute("aria-controls")).toBe("category-row-wk category-row-wg");
      expect(toggle.getAttribute("title")).toBe(t("categories.collapse", { name: "Weihnachten" }));
      // Leaf top-level rows have no toggle but keep the layout.
      expect(
        screen.queryByRole("button", { name: t("categories.collapse", { name: "Deko" }) }),
      ).toBeNull();

      await userEvent.click(toggle);
      expect(visibleNames()).toEqual(["deko", "weih"]);
      const collapsed = toggleOf("Weihnachten", false);
      expect(collapsed.getAttribute("aria-expanded")).toBe("false");
      expect(collapsed.getAttribute("title")).toBe(t("categories.expand", { name: "Weihnachten" }));
      expect(
        within(rowOf("weih")).getByText(t("categories.collapsedChildren.other", { count: 2 })),
      ).toBeTruthy();

      await userEvent.click(collapsed);
      expect(visibleNames()).toEqual(["deko", "weih", "wk", "wg"]);
      expect(within(rowOf("weih")).queryByText(/ausgeblendet/)).toBeNull();
    });

    it("collapses and expands all visible parents with the two toolbar buttons", async () => {
      renderPage();
      await screen.findByRole("table");
      const collapseAll = screen.getByRole("button", { name: t("categories.collapseAll") });
      const expandAll = screen.getByRole("button", { name: t("categories.expandAll") });
      expect(collapseAll.getAttribute("title")).toBe(t("categories.collapseAll"));
      expect(expandAll.getAttribute("title")).toBe(t("categories.expandAll"));

      await userEvent.click(collapseAll);
      expect(visibleNames()).toEqual(["deko", "weih"]);
      await userEvent.click(expandAll);
      expect(visibleNames()).toEqual(["deko", "weih", "wk", "wg"]);

      // Deactivated parents become visible with the switch; "Alle einklappen" then acts on them too.
      await userEvent.click(screen.getByRole("switch", { name: t("common.showInactive") }));
      expect(visibleNames()).toEqual(["deko", "ost", "oe", "weih", "wk", "wg"]);
      await userEvent.click(collapseAll);
      expect(visibleNames()).toEqual(["deko", "ost", "weih"]);
    });

    it("starts expanded on every mount, the state is not stored", async () => {
      const first = renderPage();
      await screen.findByRole("table");
      await userEvent.click(toggleOf("Weihnachten", true));
      expect(visibleNames()).toEqual(["deko", "weih"]);
      first.unmount();
      renderPage();
      await screen.findByRole("table");
      expect(visibleNames()).toEqual(["deko", "weih", "wk", "wg"]);
    });

    it("shows a search hit in a collapsed family with its parent, expanded", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(toggleOf("Weihnachten", true));
      const search = screen.getByRole("searchbox", { name: t("categories.search.label") });
      expect(search.getAttribute("placeholder")).toBe("Kategorie suchen");
      await userEvent.type(search, "kerzen");
      expect(visibleNames()).toEqual(["weih", "wk"]);
      expect(toggleOf("Weihnachten", true).getAttribute("aria-expanded")).toBe("true");
      await userEvent.clear(search);
      expect(visibleNames()).toEqual(["deko", "weih"]);
      await userEvent.type(search, "zzz");
      expect(await screen.findByText(t("categories.noResults"))).toBeTruthy();
    });
  });

  describe("no active account", () => {
    it("disables adding and links to the accounts", async () => {
      accounts = accounts.map((a) => ({ ...a, isActive: false }));
      renderPage();
      const add = await addButton();
      await waitFor(() => expect(add.getAttribute("aria-disabled")).toBe("true"));
      expect(add.getAttribute("title")).toBe(t("categories.needAccount"));
      expect(screen.getAllByText(t("categories.needAccount")).length).toBeGreaterThan(0);
      expect(
        screen.getByRole("link", { name: t("categories.toAccounts") }).getAttribute("href"),
      ).toBe("/admin/konten");
      await userEvent.click(add);
      expect(screen.queryByRole("dialog")).toBeNull();
    });
  });

  describe("add dialog", () => {
    it("adds a top-level category with an active account, active accounts by number", async () => {
      renderPage();
      await userEvent.click(await addButton());
      const dlg = await dialogByTitle(t("categories.form.addTitle"));
      expect(within(dlg).queryByText(/Übergeordnete Kategorie/)).toBeNull();
      expect(document.activeElement).toBe(nameField(dlg));
      await waitFor(async () => expect((await optionTextsOf(accountField(dlg))).length).toBe(2));
      expect(await optionTextsOf(accountField(dlg))).toEqual([
        "4020 – Erlöse 20 %",
        "4030 – Erlöse 10 %",
      ]);
      expect(accountField(dlg).textContent).toBe(t("categories.form.accountChoose"));

      await userEvent.type(nameField(dlg), "  Sommer ");
      await chooseOption(accountField(dlg), "4030 – Erlöse 10 %");
      await save(dlg);
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      expect(bodyOf(calls("POST")[0]!)).toEqual({
        name: "Sommer",
        proceedsAccountId: "a30",
        noCustomerDiscount: false,
      });
      expect(screen.getByRole("status").textContent).toContain(
        t("categories.created", { name: "Sommer" }),
      );
      expect(await screen.findByRole("link", { name: "Sommer" })).toBeTruthy();
    });

    it("refuses an empty name and a missing account at their fields", async () => {
      renderPage();
      await userEvent.click(await addButton());
      const dlg = await dialogByTitle(t("categories.form.addTitle"));
      await save(dlg);
      expect(nameField(dlg).getAttribute("aria-invalid")).toBe("true");
      expect(document.activeElement).toBe(nameField(dlg));
      await userEvent.type(nameField(dlg), "Neu");
      await save(dlg);
      expect(accountField(dlg).getAttribute("aria-invalid")).toBe("true");
      expect(calls("POST")).toHaveLength(0);
    });

    it("titles the subcategory dialog with the parent, shows it as text and preselects its account", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("addSub", "Weihnachten"));
      const dlg = await dialogByTitle("Unterkategorie von Weihnachten hinzufügen");
      expect(
        within(dlg).getByText(t("categories.form.parent", { parent: "Weihnachten" })),
      ).toBeTruthy();
      await waitFor(() => expect(accountField(dlg).textContent).toBe("4020 – Erlöse 20 %"));

      await userEvent.type(nameField(dlg), "Sterne");
      await save(dlg);
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      expect(bodyOf(calls("POST")[0]!)).toEqual({
        name: "Sterne",
        proceedsAccountId: "a20",
        parentId: "weih",
        noCustomerDiscount: false,
      });
      expect(await screen.findByRole("link", { name: /^Sterne/ })).toBeTruthy();
    });

    it("does not preselect the parent's account when it is deactivated", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("addSub", "Deko"));
      const dlg = await dialogByTitle("Unterkategorie von Deko hinzufügen");
      await waitFor(async () => expect((await optionTextsOf(accountField(dlg))).length).toBe(2));
      expect(accountField(dlg).textContent).toBe(t("categories.form.accountChoose"));
    });

    it("refuses a subcategory beneath a leaf with articles: the dialog closes and the status bar names the count", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("addSub", "Deko"));
      const dlg = await dialogByTitle("Unterkategorie von Deko hinzufügen");
      await waitFor(async () => expect((await optionTextsOf(accountField(dlg))).length).toBe(2));
      await userEvent.type(nameField(dlg), "Neu");
      await chooseOption(accountField(dlg), "4020 – Erlöse 20 %");
      nextError = { status: 409, body: { code: "hasArticles", count: 1 } };
      await save(dlg);

      expect((await screen.findByRole("alert")).textContent).toContain(
        "Unter „Deko“ kann keine Unterkategorie angelegt werden, weil die Kategorie 1 Artikel hat.",
      );
      await waitFor(() =>
        expect(
          screen.queryByRole("dialog", { name: "Unterkategorie von Deko hinzufügen" }),
        ).toBeNull(),
      );
      expect(calls("POST")).toHaveLength(1);
    });

    it("shows a duplicate name at the field", async () => {
      renderPage();
      await userEvent.click(await addButton());
      const dlg = await dialogByTitle(t("categories.form.addTitle"));
      await waitFor(async () => expect((await optionTextsOf(accountField(dlg))).length).toBe(2));
      await userEvent.type(nameField(dlg), "deko");
      await chooseOption(accountField(dlg), "4020 – Erlöse 20 %");
      nextError = { status: 409, body: { errors: { name: ["duplicate"] } } };
      await save(dlg);
      await waitFor(() =>
        expect(description(nameField(dlg))).toContain(t("categories.error.name.duplicate")),
      );
      expect(nameField(dlg).getAttribute("aria-invalid")).toBe("true");
      expect(screen.getByRole("dialog")).toBeTruthy();
    });

    it("explains an account that became inactive at the select and reloads the options", async () => {
      renderPage();
      await userEvent.click(await addButton());
      const dlg = await dialogByTitle(t("categories.form.addTitle"));
      await waitFor(async () => expect((await optionTextsOf(accountField(dlg))).length).toBe(2));
      await userEvent.type(nameField(dlg), "Neu");
      await chooseOption(accountField(dlg), "4030 – Erlöse 10 %");
      accounts.find((a) => a.id === "a30")!.isActive = false;
      nextError = { status: 409, body: { errors: { proceedsAccountId: ["inactive"] } } };
      await save(dlg);
      await waitFor(() =>
        expect(description(accountField(dlg))).toContain(t("categories.error.account.inactive")),
      );
      await waitFor(async () => expect((await optionTextsOf(accountField(dlg))).length).toBe(1));
      expect(accountField(dlg).textContent).toBe(t("categories.form.accountChoose"));
    });

    it("tells that the parent is no longer available and refreshes the list", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("addSub", "Weihnachten"));
      const dlg = await dialogByTitle("Unterkategorie von Weihnachten hinzufügen");
      await waitFor(() => expect(accountField(dlg).textContent).toBe("4020 – Erlöse 20 %"));
      await userEvent.type(nameField(dlg), "Sterne");
      const before = calls("GET").length;
      nextError = { status: 409, body: { errors: { parentId: ["inactive"] } } };
      await save(dlg);
      expect(await within(dlg).findByText(t("categories.error.parent"))).toBeTruthy();
      await waitFor(() => expect(calls("GET").length).toBeGreaterThan(before));
    });
  });

  describe("edit dialog", () => {
    it("keeps a deactivated current account selected and shows the parent as read-only text", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("edit", "Weihnachten | Kugeln"));
      const dlg = await dialogByTitle(t("categories.form.editTitle"));
      const name = await waitFor(() => nameField(dlg));
      expect((name as HTMLInputElement).value).toBe("Kugeln");
      await waitFor(() =>
        expect(accountField(dlg).textContent).toBe(
          t("categories.form.accountInactive", { account: "4010 – Alt" }),
        ),
      );
      expect(
        within(dlg).getByText(t("categories.form.parent", { parent: "Weihnachten" })),
      ).toBeTruthy();
      expect(within(dlg).getByText(t("categories.form.parentReadOnly"))).toBeTruthy();
      expect(within(dlg).getAllByRole("textbox")).toHaveLength(1);
      expect(document.activeElement).toBe(name);
    });

    it("saves name and account with If-Match and never sends the parent", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("edit", "Weihnachten | Kerzen"));
      const dlg = await dialogByTitle(t("categories.form.editTitle"));
      const name = await waitFor(() => nameField(dlg));
      await userEvent.clear(name);
      await userEvent.type(name, "Teelichter");
      await waitFor(() => expect(accountField(dlg).textContent).toBe("4020 – Erlöse 20 %"));
      await chooseOption(accountField(dlg), "4030 – Erlöse 10 %");
      await save(dlg);
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      const [url, init] = calls("PUT")[0] as [string, RequestInit];
      expect(url).toBe("/api/categories/wk");
      expect(JSON.parse(init.body as string)).toEqual({
        name: "Teelichter",
        proceedsAccountId: "a30",
        noCustomerDiscount: false,
      });
      expect((init.headers as Record<string, string>)["If-Match"]).toBe('"wk-v1"');
      expect(screen.getByRole("status").textContent).toContain(
        t("categories.saved", { name: "Weihnachten | Teelichter" }),
      );
    });

    it("offers no parent text for a top-level category", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("edit", "Weihnachten"));
      const dlg = await dialogByTitle(t("categories.form.editTitle"));
      await waitFor(() => nameField(dlg));
      expect(within(dlg).queryByText(t("categories.form.parentReadOnly"))).toBeNull();
    });
  });

  describe("delete", () => {
    it("refuses a category with articles: the status bar names the count and the row stays", async () => {
      renderPage();
      await screen.findByRole("table");
      nextError = { status: 409, body: { code: "hasArticles", count: 2 } };
      await userEvent.click(action("delete", "Deko"));
      await userEvent.click(
        within(await alertDialog()).getByRole("button", { name: t("categories.delete.confirm") }),
      );
      const alert = await screen.findByRole("alert");
      expect(alert.textContent).toContain(
        t("categories.hasArticles.delete", { name: "Deko", count: 2 }),
      );
      expect(alert.textContent).toContain(
        "Die Kategorie „Deko“ hat noch 2 Artikel und kann nicht gelöscht werden.",
      );
      expect(screen.queryByRole("alertdialog")).toBeNull();
      expect(rowOf("deko")).toBeTruthy();
    });

    it("names the display name in the confirmation and removes the row", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("delete", "Weihnachten | Kerzen"));
      const dlg = await alertDialog();
      expect(within(dlg).getByRole("heading").textContent).toBe(t("categories.delete.title"));
      expect(dlg.textContent).toContain(
        t("categories.delete.body", { name: "Weihnachten | Kerzen" }),
      );
      await userEvent.click(
        within(dlg).getByRole("button", { name: t("categories.delete.confirm") }),
      );
      await waitFor(() => expect(visibleNames()).toEqual(["deko", "weih", "wg"]));
      expect(calls("DELETE")[0]![0]).toBe("/api/categories/wk");
      expect(screen.getByRole("status").textContent).toContain(
        t("categories.deleted", { name: "Weihnachten | Kerzen" }),
      );
    });

    it("refuses a parent with subcategories and names how many", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("delete", "Weihnachten"));
      await userEvent.click(
        within(await alertDialog()).getByRole("button", { name: t("categories.delete.confirm") }),
      );
      const alert = await screen.findByRole("alert");
      expect(alert.textContent).toContain(t("categories.inUse.other", { count: 2 }));
      expect(rowOf("weih")).toBeTruthy();
    });

    it("shows the conflict warning on a stale ETag", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(action("delete", "Deko"));
      categories.find((c) => c.id === "deko")!.etag = '"deko-v9"';
      await userEvent.click(
        within(await alertDialog()).getByRole("button", { name: t("categories.delete.confirm") }),
      );
      expect((await screen.findByRole("alert")).textContent).toContain(t("categories.conflict"));
    });
  });

  it("has no axe violations in the list, collapsed, the dialogs and a confirmation", async () => {
    const { container } = renderPage();
    await screen.findByRole("table");
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(toggleOf("Weihnachten", true));
    expect((await axe(container)).violations).toEqual([]);
    await userEvent.click(toggleOf("Weihnachten", false));

    await userEvent.click(await addButton());
    const add = await dialogByTitle(t("categories.form.addTitle"));
    await waitFor(async () => expect((await optionTextsOf(accountField(add))).length).toBe(2));
    expect((await axe(container)).violations).toEqual([]);
    await userEvent.click(within(add).getByRole("button", { name: t("common.cancel") }));

    await userEvent.click(action("edit", "Weihnachten | Kugeln"));
    const edit = await dialogByTitle(t("categories.form.editTitle"));
    await waitFor(() =>
      expect(accountField(edit).textContent).toBe(
        t("categories.form.accountInactive", { account: "4010 – Alt" }),
      ),
    );
    expect((await axe(container)).violations).toEqual([]);
    await userEvent.click(within(edit).getByRole("button", { name: t("common.cancel") }));

    await userEvent.click(action("delete", "Deko"));
    await alertDialog();
    expect((await axe(container)).violations).toEqual([]);
  });
});
