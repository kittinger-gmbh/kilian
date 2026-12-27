import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";
import { json, renderAt, text } from "../detailsTestUtils";

// Feature 017 (ui-routes.md "Admin"; FR-001 to FR-006, FR-039): the built-in category "Kommissionsware" and its subcategories.

const BUILT_IN = "00000000-0000-7000-8000-000000000101";

const proceeds = { id: "p1", accountNumber: 4020, kind: "proceeds", name: "Erlöse 20 %" };
const clearing = { id: "c1", accountNumber: 3600, kind: "clearing", name: "Verrechnung Karten" };
const asset = { id: "a1", accountNumber: 2700, kind: "asset", name: "Kasse" };
const active = <T,>(account: T) => ({ ...account, isActive: true });

let accounts: object[];
let nextError: { status: number; body: object } | null;

const base = {
  isActive: true,
  noCustomerDiscount: false,
  activeArticleCount: 0,
  isBuiltIn: false,
  isCommission: false,
};
const builtIn = {
  ...base,
  id: BUILT_IN,
  name: "Kommissionsware",
  displayName: "Kommissionsware",
  parentId: null,
  proceedsAccount: null,
  isLeaf: false,
  subcategoryCount: 1,
  isBuiltIn: true,
  isCommission: true,
  etag: '"b"',
};
const cards = {
  ...base,
  id: "k1",
  name: "Karten",
  displayName: "Kommissionsware | Karten",
  parentId: BUILT_IN,
  proceedsAccount: active(clearing),
  isLeaf: true,
  subcategoryCount: 0,
  isCommission: true,
  etag: '"k"',
};
const drinks = {
  ...base,
  id: "d1",
  name: "Getränke",
  displayName: "Getränke",
  parentId: null,
  proceedsAccount: active(proceeds),
  isLeaf: true,
  subcategoryCount: 0,
  etag: '"d"',
};
const categories = [drinks, builtIn, cards];

const detailsOf = (category: (typeof categories)[number]) => ({
  ...category,
  created: { at: "2026-03-01T10:00:00Z", by: "system" },
  lastChanged: { at: "2026-03-01T10:00:00Z", by: "system" },
  parent: category.parentId
    ? { id: BUILT_IN, displayName: "Kommissionsware", isActive: true }
    : null,
  subcategories: category.isBuiltIn
    ? [{ id: "k1", displayName: "Kommissionsware | Karten", isActive: true }]
    : [],
});

const fetchMock = vi.fn();

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, accounts));
    if (url === "/api/categories" && method === "GET")
      return Promise.resolve(json(200, categories));
    if (nextError && method !== "GET") {
      const error = nextError;
      nextError = null;
      return Promise.resolve(json(error.status, { status: error.status, ...error.body }));
    }
    if (url === "/api/categories" && method === "POST")
      return Promise.resolve(json(201, cards, { ETag: '"n"' }));
    const match = /^\/api\/categories\/([^/]+)(\/history)?$/.exec(url);
    if (match) {
      if (match[2]) return Promise.resolve(json(200, []));
      const found = categories.find((c) => c.id === match[1]);
      if (found) return Promise.resolve(json(200, detailsOf(found), { ETag: found.etag }));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const sent = (method: string) =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === method);
const bodyOf = (call: unknown[]) =>
  JSON.parse((call[1] as RequestInit).body as string) as Record<string, unknown>;

const rowOf = async (id: string) => {
  await screen.findByRole("table");
  return document.getElementById(`category-row-${id}`)!;
};
const actionNames = (scope: HTMLElement) =>
  within(scope)
    .getAllByRole("button")
    .map((b) => b.getAttribute("aria-label"))
    .filter((name) => name !== null && !/klappen/.test(name));
const addSubName = t("categories.action.addSub.label", { name: "Kommissionsware" });
const editName = (name: string) => t("categories.action.edit.label", { name });
const accountField = (dialog: HTMLElement, label: string) =>
  within(dialog).getByRole("combobox", { name: new RegExp(`^${label}`) });

async function openAddSub() {
  await userEvent.click(await screen.findByRole("button", { name: addSubName }));
  return screen.findByRole("dialog");
}

describe("Kommissionsware in Kategorien", () => {
  beforeEach(() => {
    setViewport(false);
    accounts = [active(asset), active(clearing), active(proceeds)];
    nextError = null;
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the built-in category as fixed, without an account, with edit and add only", async () => {
    renderAt("/admin/kategorien");
    const row = await rowOf(BUILT_IN);

    expect(within(row).getByText("Fest")).toBeTruthy();
    expect(within(row).getAllByRole("cell")[0]!.textContent).toBe("–");
    expect(actionNames(row)).toEqual([addSubName, editName("Kommissionsware")]);
    // Its subcategories and the other categories keep all their actions.
    const sub = await rowOf("k1");
    expect(within(sub).queryByText("Fest")).toBeNull();
    expect(actionNames(sub)).toHaveLength(3);
    expect(actionNames(await rowOf("d1"))).toHaveLength(4);
  });

  it("edits only Kein Kundenrabatt of the built-in category", async () => {
    renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("button", { name: editName("Kommissionsware") }));
    const dialog = await screen.findByRole("dialog");
    const check = await within(dialog).findByRole("checkbox", {
      name: t("categories.noCustomerDiscount"),
    });

    expect(within(dialog).queryByRole("textbox")).toBeNull();
    expect(within(dialog).queryByRole("combobox")).toBeNull();
    await userEvent.click(check);
    await userEvent.click(within(dialog).getByRole("button", { name: t("categories.form.save") }));

    await waitFor(() => expect(sent("PUT")).toHaveLength(1));
    expect(bodyOf(sent("PUT")[0]!)).toEqual({
      name: "Kommissionsware",
      proceedsAccountId: null,
      noCustomerDiscount: true,
    });
  });

  it("offers proceeds accounts and Verrechnungskonten below Kommissionsware, none preselected", async () => {
    renderAt("/admin/kategorien");
    const dialog = await openAddSub();
    const account = accountField(dialog, "Konto");

    await waitFor(async () => expect(await optionTextsOf(account)).toHaveLength(2));
    expect(await optionTextsOf(account)).toEqual([
      "3600 – Verrechnung Karten",
      "4020 – Erlöse 20 %",
    ]);
    expect(account.textContent).toBe(t("categories.form.accountChoose"));

    await userEvent.type(
      within(dialog).getByRole("textbox", { name: t("categories.form.name") }),
      "Keramik",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: t("categories.form.save") }));
    expect(within(dialog).getByText("Bitte ein Konto wählen.")).toBeTruthy();
    await chooseOption(account, "3600 – Verrechnung Karten");
    await userEvent.click(within(dialog).getByRole("button", { name: t("categories.form.save") }));

    await waitFor(() => expect(sent("POST")).toHaveLength(1));
    expect(bodyOf(sent("POST")[0]!)).toEqual({
      name: "Keramik",
      proceedsAccountId: "c1",
      parentId: BUILT_IN,
      noCustomerDiscount: false,
    });
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("offers both account kinds when a commission subcategory is edited", async () => {
    renderAt("/admin/kategorien");
    await userEvent.click(
      await screen.findByRole("button", { name: editName("Kommissionsware | Karten") }),
    );
    const dialog = await screen.findByRole("dialog");
    await within(dialog).findByRole("textbox", { name: t("categories.form.name") });
    const account = accountField(dialog, "Konto");

    await waitFor(async () => expect(await optionTextsOf(account)).toHaveLength(2));
  });

  it("offers no Verrechnungskonto to other categories", async () => {
    renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("button", { name: t("categories.add") }));
    const dialog = await screen.findByRole("dialog");
    const account = accountField(dialog, t("categories.form.account"));

    await waitFor(async () => expect(await optionTextsOf(account)).toEqual(["4020 – Erlöse 20 %"]));
  });

  it("can add a commission subcategory when only a Verrechnungskonto is active", async () => {
    accounts = [active(clearing), { ...proceeds, isActive: false }];
    renderAt("/admin/kategorien");

    const addSub = await screen.findByRole("button", { name: addSubName });
    await screen.findByText(t("categories.needAccount"), { selector: "p" });
    expect(addSub.getAttribute("aria-disabled")).toBeNull();
    const dialog = await openAddSub();
    await waitFor(async () =>
      expect(await optionTextsOf(accountField(dialog, "Konto"))).toEqual([
        "3600 – Verrechnung Karten",
      ]),
    );
  });

  it("explains a refused account kind at the field", async () => {
    nextError = { status: 409, body: { errors: { proceedsAccountId: ["accountKind"] } } };
    renderAt("/admin/kategorien");
    const dialog = await openAddSub();
    await userEvent.type(
      within(dialog).getByRole("textbox", { name: t("categories.form.name") }),
      "Keramik",
    );
    const account = accountField(dialog, "Konto");
    await waitFor(async () => expect(await optionTextsOf(account)).toHaveLength(2));
    await chooseOption(account, "3600 – Verrechnung Karten");
    await userEvent.click(within(dialog).getByRole("button", { name: t("categories.form.save") }));

    expect(
      await within(dialog).findByText("Dieses Konto ist für diese Kategorie nicht erlaubt."),
    ).toBeTruthy();
  });

  it("shows the built-in category on its details page as fixed with edit and add only", async () => {
    renderAt(`/admin/kategorien/${BUILT_IN}`);
    await screen.findByRole("heading", { level: 1, name: "Kommissionsware Fest" });
    const terms = screen.getAllByRole("term");
    const valueOf = (term: string) =>
      text(terms.find((dt) => text(dt) === term)!.nextElementSibling!);
    expect(valueOf(t("categories.details.account"))).toBe("–");
    expect(valueOf(t("categories.details.selectable"))).toBe(t("categories.details.selectable.no"));
    expect(screen.getByRole("button", { name: addSubName })).toBeTruthy();
    expect(screen.getByRole("button", { name: editName("Kommissionsware") })).toBeTruthy();
    for (const action of ["deactivate", "delete"] as const) {
      expect(
        screen.queryByRole("button", {
          name: t(`categories.action.${action}.label`, { name: "Kommissionsware" }),
        }),
      ).toBeNull();
    }

    await userEvent.click(screen.getByRole("button", { name: addSubName }));
    const dialog = await screen.findByRole("dialog");
    await waitFor(async () =>
      expect(await optionTextsOf(accountField(dialog, "Konto"))).toHaveLength(2),
    );
  });
});
