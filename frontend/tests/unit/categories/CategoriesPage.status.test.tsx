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

// Assumed contract (implemented by T094/T095), see contracts/ui-routes.md "Kategorien":
//   - Row actions "Kategorie {displayName} deaktivieren/reaktivieren" open a confirmation
//     (role alertdialog) with the FR-029 cascade text; confirming sends
//     PUT /api/categories/{id}/active { isActive } with the target's ETag as If-Match.
//   - Response `{ category, changed: [{ id, displayName, isActive }] }`; the status bar names the count.
//   - 409 `{ code: "reactivationBlocked", blockedBy: { type: "proceedsAccount", id, label } }`, 412.
//   - "Unterkategorie hinzufügen" on a deactivated parent is `aria-disabled` with a tooltip.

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
  activeArticleCount: number;
  etag: string;
}

const fetchMock = vi.fn();
let categories: Cat[];
let blocked: boolean;
let stale: boolean;

const json = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });

const okAccount: Acc = {
  id: "a20",
  accountNumber: 4020,
  kind: "proceeds",
  name: "Erlöse 20 %",
  isActive: true,
};

function cat(
  id: string,
  name: string,
  opts: { parent?: Cat; isActive?: boolean; subs?: number; account?: Acc } = {},
): Cat {
  return {
    id,
    name,
    displayName: opts.parent ? `${opts.parent.name} | ${name}` : name,
    parentId: opts.parent?.id ?? null,
    proceedsAccount: opts.account ?? okAccount,
    isActive: opts.isActive ?? true,
    isLeaf: (opts.subs ?? 0) === 0,
    subcategoryCount: opts.subs ?? 0,
    activeArticleCount: 0,
    etag: `"${id}-v1"`,
  };
}

const activeCalls = () =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      /^\/api\/categories\/[^/]+\/active$/.test(String(url)) &&
      (init as RequestInit | undefined)?.method === "PUT",
  );
const listCalls = () =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      url === "/api/categories" && ((init as RequestInit | undefined)?.method ?? "GET") === "GET",
  );

/** Fake server with the planner: a parent drags its active subcategories along; a subcategory
 *  reactivation brings a deactivated parent back. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, [okAccount]));
    if (url === "/api/categories" && method === "GET")
      return Promise.resolve(json(200, categories));
    const match = /^\/api\/categories\/([^/]+)\/active$/.exec(url);
    if (match && method === "PUT") {
      const target = categories.find((c) => c.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      const ifMatch = (init?.headers as Record<string, string> | undefined)?.["If-Match"];
      if (stale || ifMatch !== target.etag) {
        stale = false;
        return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      }
      const next = (JSON.parse(init!.body as string) as { isActive: boolean }).isActive;
      if (next && blocked) {
        return Promise.resolve(
          json(409, {
            status: 409,
            traceId: "t",
            code: "reactivationBlocked",
            blockedBy: { type: "proceedsAccount", id: "a10", label: "4010 – Alt" },
          }),
        );
      }
      const changed = [target];
      if (!next) {
        changed.push(...categories.filter((c) => c.parentId === target.id && c.isActive));
      } else {
        const parent = categories.find((c) => c.id === target.parentId);
        if (parent && !parent.isActive) changed.push(parent);
      }
      for (const c of changed) {
        c.isActive = next;
        c.etag = `"${c.id}-v2"`;
      }
      return Promise.resolve(
        json(200, {
          category: target,
          changed: changed.map((c) => ({
            id: c.id,
            displayName: c.displayName,
            isActive: c.isActive,
          })),
        }),
      );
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

const act = (key: "deactivate" | "reactivate" | "addSub", name: string) =>
  screen.getByRole("button", { name: t(`categories.action.${key}.label`, { name }) });
const alertDialog = () => screen.findByRole("alertdialog");
const showInactive = () =>
  userEvent.click(screen.getByRole("switch", { name: t("common.showInactive") }));
const rowOf = (id: string) => document.getElementById(`category-row-${id}`)!;
const normalise = (text: string | null) => (text ?? "").replace(/\s+/g, " ").trim();

describe("CategoriesPage status (US4)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    blocked = false;
    stale = false;
    const weih = cat("weih", "Weihnachten", { subs: 3 });
    const ostern = cat("ost", "Ostern", { isActive: false, subs: 1 });
    categories = [
      cat("deko", "Deko"),
      ostern,
      cat("oe", "Eier", { parent: ostern, isActive: false }),
      weih,
      cat("wk", "Kerzen", { parent: weih }),
      cat("wg", "Kugeln", { parent: weih }),
      cat("ws", "Sterne", { parent: weih }),
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("deactivates a parent after a confirmation that names its subcategories, with the target's ETag", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(act("deactivate", "Weihnachten"));
    const dlg = await alertDialog();
    expect(
      within(dlg).getByRole("heading", { name: t("categories.deactivate.title") }),
    ).toBeTruthy();
    expect(normalise(dlg.textContent)).toContain(
      "„Weihnachten“ und ihre 3 Unterkategorien „Kerzen“, „Kugeln“ und „Sterne“ werden deaktiviert",
    );
    expect(activeCalls()).toHaveLength(0);

    await userEvent.click(
      within(dlg).getByRole("button", { name: t("categories.deactivate.confirm") }),
    );
    await waitFor(() => expect(activeCalls()).toHaveLength(1));
    const [url, init] = activeCalls()[0]!;
    expect(url).toBe("/api/categories/weih/active");
    expect((init as RequestInit).headers).toMatchObject({ "If-Match": '"weih-v1"' });
    expect(JSON.parse((init as RequestInit).body as string)).toEqual({ isActive: false });

    expect((await screen.findByRole("status")).textContent).toContain(
      t("categories.deactivated.other", { count: 4 }),
    );
    // The list was refreshed: the deactivated family is hidden now.
    await waitFor(() => expect(rowOf("weih")).toBeNull());
  });

  it("deactivates a subcategory on its own and names it by display name", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(act("deactivate", "Weihnachten | Kerzen"));
    const dlg = await alertDialog();
    expect(normalise(dlg.textContent)).toContain("„Weihnachten | Kerzen“ wird deaktiviert");
    await userEvent.click(
      within(dlg).getByRole("button", { name: t("categories.deactivate.confirm") }),
    );
    expect((await screen.findByRole("status")).textContent).toContain(
      t("categories.deactivated.one", { name: "Weihnachten | Kerzen" }),
    );
  });

  it("reactivates a subcategory together with its deactivated parent and counts both", async () => {
    renderPage();
    await screen.findByRole("table");
    await showInactive();
    await userEvent.click(act("reactivate", "Ostern | Eier"));
    const dlg = await alertDialog();
    expect(
      within(dlg).getByRole("heading", { name: t("categories.reactivate.title") }),
    ).toBeTruthy();
    expect(normalise(dlg.textContent)).toContain(
      "„Ostern | Eier“ und die übergeordnete Kategorie „Ostern“ werden reaktiviert",
    );
    await userEvent.click(
      within(dlg).getByRole("button", { name: t("categories.reactivate.confirm") }),
    );
    await waitFor(() => expect(activeCalls()).toHaveLength(1));
    expect((activeCalls()[0]![1] as RequestInit).headers).toMatchObject({
      "If-Match": '"oe-v1"',
    });
    expect(JSON.parse((activeCalls()[0]![1] as RequestInit).body as string)).toEqual({
      isActive: true,
    });
    expect((await screen.findByRole("status")).textContent).toContain(
      t("categories.reactivated.other", { count: 2 }),
    );
  });

  it("tells that reactivating a parent keeps its subcategories deactivated", async () => {
    renderPage();
    await screen.findByRole("table");
    await showInactive();
    await userEvent.click(act("reactivate", "Ostern"));
    const dlg = await alertDialog();
    expect(normalise(dlg.textContent)).toContain(
      "Die Unterkategorien bleiben deaktiviert und können einzeln reaktiviert werden.",
    );
  });

  it("sends nothing when the confirmation is cancelled", async () => {
    renderPage();
    await screen.findByRole("table");
    await userEvent.click(act("deactivate", "Weihnachten"));
    const dlg = await alertDialog();
    await userEvent.click(within(dlg).getByRole("button", { name: t("common.cancel") }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(activeCalls()).toHaveLength(0);
    expect(screen.queryByRole("status")?.textContent ?? "").toBe("");
  });

  it("explains reactivationBlocked with a link to the account, in the error tone", async () => {
    blocked = true;
    renderPage();
    await screen.findByRole("table");
    await showInactive();
    await userEvent.click(act("reactivate", "Ostern"));
    await userEvent.click(
      within(await alertDialog()).getByRole("button", { name: t("categories.reactivate.confirm") }),
    );
    const alert = await screen.findByRole("alert");
    await waitFor(() =>
      expect(normalise(alert.textContent)).toContain(
        `${t("categories.reactivationBlocked.before")}4010 – Alt${t("categories.reactivationBlocked.after")}`,
      ),
    );
    expect(within(alert).getByRole("link").getAttribute("href")).toBe("/admin/konten/a10");
  });

  it("shows the conflict warning and refreshes the list on 412", async () => {
    stale = true;
    renderPage();
    await screen.findByRole("table");
    const before = listCalls().length;
    await userEvent.click(act("deactivate", "Deko"));
    await userEvent.click(
      within(await alertDialog()).getByRole("button", { name: t("categories.deactivate.confirm") }),
    );
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain(t("categories.conflict"));
    await waitFor(() => expect(listCalls().length).toBeGreaterThan(before));
    expect(screen.queryByRole("alertdialog")).toBeNull();
  });

  it("disables 'Unterkategorie hinzufügen' on a deactivated parent with an explanation", async () => {
    renderPage();
    await screen.findByRole("table");
    await showInactive();
    const button = act("addSub", "Ostern");
    expect(button.getAttribute("aria-disabled")).toBe("true");
    expect(button.getAttribute("title")).toBe("Ostern muss zuerst reaktiviert werden.");
    await userEvent.click(button);
    expect(screen.queryByRole("dialog")).toBeNull();
    // Active parents keep the working button.
    expect(act("addSub", "Weihnachten").getAttribute("aria-disabled")).toBeNull();
  });

  it("has no axe violations with a status confirmation open", async () => {
    const { container } = renderPage();
    await screen.findByRole("table");
    await userEvent.click(act("deactivate", "Weihnachten"));
    await alertDialog();
    expect((await axe(container)).violations).toEqual([]);
  });
});
