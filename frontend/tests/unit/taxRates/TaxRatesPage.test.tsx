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
import { chooseOption, optionTextsOf } from "../selectHelpers";

const rksvLabelOf = (letter: "A" | "B" | "C" | "D" | "E") => t(`taxRates.rksv.${letter}`);

// Assumed contract (implemented by T041-T044), see contracts/ui-routes.md "Steuersätze":
//   - `TaxRatesPage` is the default export of sections/admin/taxRates/TaxRatesPage.tsx, rendered inside
//     AuthContext + SessionContext + a router; it reaches the API through global `fetch`.
//   - Columns: Steuersatz (link to the details page), Erlöskonten (count), Aktionen. No edit action.
//   - Server errors: 409 with `errors.percentage = ["duplicate"]`, 409 `{ code: "inUse", count }`,
//     412 and 404 as for vendors.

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
  rksvCategory?: string | null;
}

const NBSP = "\u00a0";
const fetchMock = vi.fn();
let rates: Rate[];
let version: number;
/** Feature 012: once a register is in operation the server requires an RKSV category on create. */
let inOperation: boolean;

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const rate = (id: string, percentage: number, isActive = true, count = 0): Rate => ({
  id,
  percentage,
  isActive,
  proceedsAccountCount: count,
  etag: `"${id}-v1"`,
});

const calls = (method: string) =>
  fetchMock.mock.calls.filter(
    ([, init]) => ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );

/** Fake server: list, create (duplicate -> 409), active (If-Match) and delete (inUse -> 409). */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/tax-rates" && method === "GET") return Promise.resolve(json(200, rates));
    if (url === "/api/tax-rates" && method === "POST") {
      const { percentage, rksvCategory } = JSON.parse(init!.body as string) as {
        percentage: number;
        rksvCategory: string | null;
      };
      if (inOperation && !rksvCategory) {
        return Promise.resolve(
          json(400, { status: 400, traceId: "t", errors: { rksvCategory: ["required"] } }),
        );
      }
      if (rates.some((r) => r.percentage === percentage)) {
        return Promise.resolve(
          json(409, { status: 409, traceId: "t", errors: { percentage: ["duplicate"] } }),
        );
      }
      const created = { ...rate(`new-${rates.length}`, percentage), rksvCategory };
      rates.push(created);
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    const match = /^\/api\/tax-rates\/([^/]+)(\/active)?$/.exec(url);
    if (match) {
      const target = rates.find((r) => r.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      const ifMatch = (init?.headers as Record<string, string> | undefined)?.["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      if (method === "PUT") {
        target.isActive = (JSON.parse(init!.body as string) as { isActive: boolean }).isActive;
        target.etag = `"${target.id}-v${++version}"`;
        return Promise.resolve(json(200, target, { ETag: target.etag }));
      }
      if (method === "DELETE") {
        if (target.proceedsAccountCount > 0) {
          return Promise.resolve(
            json(409, {
              status: 409,
              traceId: "t",
              code: "inUse",
              count: target.proceedsAccountCount,
            }),
          );
        }
        rates = rates.filter((r) => r !== target);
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
          <TaxRatesPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const pct = (value: string) => `${value}${NBSP}%`;
const toggle = () => screen.findByRole("switch", { name: t("common.showInactive") });
const addButton = () => screen.findByRole("button", { name: t("taxRates.add") });
const row = (value: string) => screen.getByRole("row", { name: new RegExp(`^${value}\\s%`) });
const rowAction = (key: "deactivate" | "reactivate" | "delete", value: string) =>
  screen.getByRole("button", {
    name: new RegExp(t(`taxRates.action.${key}.label`, { name: `${value}\\s%` })),
  });
const dialogEl = () => screen.findByRole("alertdialog");
const confirmWith = async (kind: "deactivate" | "reactivate" | "delete") => {
  const dlg = await dialogEl();
  await userEvent.click(within(dlg).getByRole("button", { name: t(`taxRates.${kind}.confirm`) }));
};
const addDialog = () => screen.getByRole("dialog", { name: t("taxRates.form.addTitle") });
const field = () =>
  within(addDialog()).getByRole("textbox", { name: t("taxRates.form.percentage") });
const normalise = (text: string | null) => (text ?? "").replace(/\u00a0/g, " ");

/** The visible text of everything the field points to with aria-describedby. */
function description(el: HTMLElement) {
  return (el.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

describe("TaxRatesPage (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    inOperation = false;
    rates = [
      { ...rate("a", 20, true, 3), rksvCategory: "normal" },
      { ...rate("b", 10, true, 1), rksvCategory: "reduced1" },
      rate("c", 7.5),
      rate("d", 13, false),
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the empty state", async () => {
    rates = [];
    renderPage();
    expect(await screen.findByText(t("taxRates.empty"))).toBeTruthy();
    expect(screen.getByRole("heading", { level: 1, name: t("taxRates.title") })).toBeTruthy();
    expect(await addButton()).toBeTruthy();
  });

  it("lists formatted rates with a right-aligned count column and links, without an edit action", async () => {
    renderPage();
    await screen.findByRole("table");
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      t("taxRates.column.rate"),
      t("taxRates.column.rksv"),
      t("taxRates.column.accounts"),
      t("common.column.actions"),
    ]);
    const r20 = row("20");
    const link = within(r20).getByRole("link");
    expect(link.textContent).toBe(pct("20"));
    expect(link.getAttribute("href")).toBe("/admin/steuersaetze/a");
    const count = within(r20).getAllByRole("cell")[1]!;
    expect(count.textContent).toBe("3");
    expect(count.className).toMatch(/numeric/);
    expect(within(row("7,5")).getByRole("link").textContent).toBe(pct("7,5"));
    expect(screen.queryByText(pct("13"))).toBeNull();
    expect(screen.queryByRole("button", { name: /bearbeiten/i })).toBeNull();
  });

  it("shows the RKSV letter of each rate, a dash while none is assigned", async () => {
    renderPage();
    await screen.findByRole("table");
    const letterOf = (value: string) => within(row(value)).getAllByRole("cell")[0]!.textContent;
    expect(letterOf("20")).toBe("A");
    expect(letterOf("10")).toBe("B");
    expect(letterOf("7,5")).toBe("–");
  });

  it("filters by the formatted text and shows no results", async () => {
    renderPage();
    await screen.findByRole("table");
    const search = screen.getByRole("searchbox", { name: t("taxRates.search.label") });
    expect(search.getAttribute("placeholder")).toBe("Steuersatz suchen");

    await userEvent.type(search, "7,5");
    expect(screen.getByRole("link", { name: pct("7,5") })).toBeTruthy();
    expect(screen.queryByRole("link", { name: pct("20") })).toBeNull();

    await userEvent.clear(search);
    await userEvent.type(search, "99");
    expect(await screen.findByText(t("taxRates.noResults"))).toBeTruthy();
  });

  it("hides deactivated rates until the switch is on and marks them with a badge", async () => {
    renderPage();
    const box = await toggle();
    await screen.findByRole("table");
    expect((box as HTMLInputElement).checked).toBe(false);
    const before = calls("GET").length;

    await userEvent.click(box);
    const inactive = await screen.findByRole("row", { name: /^13\s%/ });
    expect(within(inactive).getByText(t("common.status.inactive"))).toBeTruthy();
    expect(screen.getAllByText(t("common.status.inactive"))).toHaveLength(1);
    expect(calls("GET")).toHaveLength(before);

    await userEvent.click(box);
    expect(screen.queryByRole("link", { name: pct("13") })).toBeNull();
  });

  it("shows onlyInactive when every rate is deactivated", async () => {
    rates = [rate("d", 13, false)];
    renderPage();
    expect(await screen.findByText(t("taxRates.onlyInactive"))).toBeTruthy();
  });

  describe("add dialog", () => {
    it("opens focused on the field with label and hint", async () => {
      renderPage();
      await userEvent.click(await addButton());
      expect(addDialog()).toBeTruthy();
      expect(document.activeElement).toBe(field());
      expect(field().getAttribute("inputmode")).toBe("decimal");
      expect(description(field())).toContain(t("taxRates.form.percentageHint"));
    });

    it.each([
      ["", "taxRates.error.percentage.required"],
      ["abc", "taxRates.error.percentage.format"],
      ["-1", "taxRates.error.percentage.format"],
      ["101", "taxRates.error.percentage.outOfRange"],
      ["7,555", "taxRates.error.percentage.tooManyDecimals"],
    ] as const)("refuses %j at the field and keeps the value", async (input, key) => {
      renderPage();
      await userEvent.click(await addButton());
      if (input) await userEvent.type(field(), input);
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );

      expect(field().getAttribute("aria-invalid")).toBe("true");
      expect(description(field())).toContain(t(key));
      expect((field() as HTMLInputElement).value).toBe(input);
      expect(document.activeElement).toBe(field());
      expect(calls("POST")).toHaveLength(0);
    });

    it("sends the number, confirms with the formatted rate and lists it", async () => {
      renderPage();
      await userEvent.click(await addButton());
      await userEvent.type(field(), "5,5");
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );

      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      expect(JSON.parse((calls("POST")[0]![1] as RequestInit).body as string)).toEqual({
        percentage: 5.5,
        rksvCategory: null,
      });
      expect(normalise(screen.getByRole("status").textContent)).toContain(
        normalise(t("taxRates.created", { name: pct("5,5") })),
      );
      expect(await screen.findByRole("link", { name: pct("5,5") })).toBeTruthy();
    });

    it("shows a server duplicate at the field and keeps the dialog open", async () => {
      renderPage();
      await userEvent.click(await addButton());
      await userEvent.type(field(), "20");
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );

      await waitFor(() =>
        expect(description(field())).toContain(t("taxRates.error.percentage.duplicate")),
      );
      expect(field().getAttribute("aria-invalid")).toBe("true");
      expect((field() as HTMLInputElement).value).toBe("20");
    });

    const rksvSelect = () =>
      within(addDialog()).getByRole("combobox", {
        name: new RegExp(`^${t("taxRates.form.rksvCategory")}`),
      });

    it("offers the five RKSV categories with their letters and hints at the optional field", async () => {
      renderPage();
      await userEvent.click(await addButton());
      expect(await optionTextsOf(rksvSelect())).toEqual(
        (["A", "B", "C", "D", "E"] as const).map(rksvLabelOf),
      );
      expect(description(rksvSelect())).toContain(t("taxRates.form.rksvCategoryHint"));
    });

    it("sends the chosen RKSV category", async () => {
      renderPage();
      await userEvent.click(await addButton());
      await userEvent.type(field(), "12");
      await chooseOption(rksvSelect(), rksvLabelOf("C"));
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );

      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      expect(JSON.parse((calls("POST")[0]![1] as RequestInit).body as string)).toEqual({
        percentage: 12,
        rksvCategory: "reduced2",
      });
    });

    it("shows the server's required error at the RKSV select once a register is in operation", async () => {
      inOperation = true;
      renderPage();
      await userEvent.click(await addButton());
      await userEvent.type(field(), "12");
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );

      await waitFor(() =>
        expect(description(rksvSelect())).toContain(t("taxRates.error.rksvCategory.required")),
      );
      expect(rksvSelect().getAttribute("aria-invalid")).toBe("true");
      expect(addDialog()).toBeTruthy();
      expect(document.activeElement).toBe(rksvSelect());
      expect(normalise((field() as HTMLInputElement).value)).toBe("12");
    });

    it("clears the RKSV error when a category is chosen and saves", async () => {
      inOperation = true;
      renderPage();
      await userEvent.click(await addButton());
      await userEvent.type(field(), "12");
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );
      await waitFor(() => expect(rksvSelect().getAttribute("aria-invalid")).toBe("true"));

      await chooseOption(rksvSelect(), rksvLabelOf("A"));
      expect(rksvSelect().getAttribute("aria-invalid")).toBeNull();
      await userEvent.click(
        within(addDialog()).getByRole("button", { name: t("taxRates.form.save") }),
      );

      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      // The first POST was refused (required); the saved one is the last.
      expect(JSON.parse((calls("POST").at(-1)![1] as RequestInit).body as string)).toEqual({
        percentage: 12,
        rksvCategory: "normal",
      });
    });

    it("has no axe violations with the dialog open", async () => {
      renderPage();
      await userEvent.click(await addButton());
      expect((await axe(addDialog())).violations).toEqual([]);
    });
  });

  describe("status changes and delete", () => {
    it("deactivates after confirmation with the usage sentence and If-Match", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("deactivate", "20"));
      const dlg = await dialogEl();
      expect(normalise(within(dlg).getByRole("heading").textContent)).toBe(
        normalise(t("taxRates.deactivate.title", { name: pct("20") })),
      );
      expect(dlg.textContent).toContain(t("taxRates.deactivate.body"));
      expect(dlg.textContent).toContain(t("taxRates.deactivate.usedBy.other", { count: 3 }));
      expect(calls("PUT")).toHaveLength(0);
      await confirmWith("deactivate");

      await waitFor(() =>
        expect(normalise(screen.getByRole("status").textContent)).toContain(
          normalise(t("taxRates.deactivated", { name: pct("20") })),
        ),
      );
      const [url, init] = calls("PUT")[0] as [string, RequestInit];
      expect(url).toBe("/api/tax-rates/a/active");
      expect(JSON.parse(init.body as string)).toEqual({ isActive: false });
      expect((init.headers as Record<string, string>)["If-Match"]).toBe('"a-v1"');
      expect(screen.queryByRole("link", { name: pct("20") })).toBeNull();
    });

    it("uses the singular for one account and omits the sentence for none", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("deactivate", "10"));
      expect((await dialogEl()).textContent).toContain(t("taxRates.deactivate.usedBy.one"));
      await userEvent.click(
        within(await dialogEl()).getByRole("button", { name: t("common.cancel") }),
      );
      await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());

      await userEvent.click(rowAction("deactivate", "7,5"));
      const dlg = await dialogEl();
      expect(dlg.textContent).toContain(t("taxRates.deactivate.body"));
      expect(dlg.textContent).not.toContain("behält");
      expect(dlg.textContent).not.toContain("behalten");
    });

    it("reactivates a deactivated rate after confirmation", async () => {
      renderPage();
      await userEvent.click(await toggle());
      await screen.findByRole("row", { name: /^13\s%/ });
      await userEvent.click(rowAction("reactivate", "13"));
      expect((await dialogEl()).textContent).toContain(t("taxRates.reactivate.body"));
      await confirmWith("reactivate");
      await waitFor(() =>
        expect(normalise(screen.getByRole("status").textContent)).toContain(
          normalise(t("taxRates.reactivated", { name: pct("13") })),
        ),
      );
      expect(JSON.parse((calls("PUT")[0]![1] as RequestInit).body as string)).toEqual({
        isActive: true,
      });
    });

    it("names the rate in the delete confirmation, says it cannot be undone and deletes", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("delete", "7,5"));
      const dlg = await dialogEl();
      expect(normalise(dlg.textContent)).toContain("7,5 %");
      expect(dlg.textContent).toContain(t("taxRates.delete.body"));
      await confirmWith("delete");

      await waitFor(() =>
        expect(normalise(screen.getByRole("status").textContent)).toContain(
          normalise(t("taxRates.deleted", { name: pct("7,5") })),
        ),
      );
      expect(calls("DELETE")).toHaveLength(1);
      expect(screen.queryByRole("link", { name: pct("7,5") })).toBeNull();
    });

    it("explains inUse in the status bar (singular and plural) and keeps the row", async () => {
      renderPage();
      await screen.findByRole("table");
      await userEvent.click(rowAction("delete", "20"));
      await confirmWith("delete");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(
          t("taxRates.inUse.other", { count: 3 }),
        ),
      );
      expect(screen.getByRole("link", { name: pct("20") })).toBeTruthy();
      expect(screen.queryByRole("alertdialog")).toBeNull();

      await userEvent.click(rowAction("delete", "10"));
      await confirmWith("delete");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(t("taxRates.inUse.one")),
      );
    });

    it("shows the conflict warning on 412 and refreshes", async () => {
      renderPage();
      await screen.findByRole("table");
      rates[1]!.etag = '"b-v9"';
      const before = calls("GET").length;
      await userEvent.click(rowAction("deactivate", "10"));
      await confirmWith("deactivate");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(t("taxRates.conflict")),
      );
      await waitFor(() => expect(calls("GET").length).toBeGreaterThan(before));
      expect(rates[1]!.isActive).toBe(true);
    });

    it("shows gone on 404 and refreshes", async () => {
      renderPage();
      await screen.findByRole("table");
      rates = rates.filter((r) => r.id !== "b");
      await userEvent.click(rowAction("delete", "10"));
      await confirmWith("delete");
      await waitFor(() =>
        expect(screen.getByRole("alert").textContent).toContain(t("taxRates.gone")),
      );
      await waitFor(() => expect(screen.queryByRole("link", { name: pct("10") })).toBeNull());
    });
  });

  it("has no axe violations in the list, the add dialog and a confirmation", async () => {
    const { container } = renderPage();
    await screen.findByRole("table");
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(await addButton());
    expect((await axe(container)).violations).toEqual([]);
    await userEvent.click(within(addDialog()).getByRole("button", { name: t("common.cancel") }));

    await userEvent.click(rowAction("delete", "7,5"));
    await dialogEl();
    expect((await axe(container)).violations).toEqual([]);
  });
});
