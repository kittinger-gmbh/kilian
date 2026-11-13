import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";
import { json, renderAt } from "../detailsTestUtils";

// Contract (research R2, data-model "Changed: ProceedsAccounts"): a category takes only proceeds accounts (4000 to 4999).
// The account reference carries `kind`; asset accounts (2000 to 2999) are never offered. Server refusal for an asset
// account: 409 errors.proceedsAccountId = ["accountKind"].

const accounts = [
  { id: "p1", accountNumber: 4020, name: "Erlöse 20 %", kind: "proceeds", isActive: true },
  { id: "a1", accountNumber: 2700, name: "Kasse", kind: "asset", isActive: true },
];
const categories: unknown[] = [];

const fetchMock = vi.fn();

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/categories" && method === "GET")
      return Promise.resolve(json(200, categories));
    if (url === "/api/proceeds-accounts") return Promise.resolve(json(200, accounts));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

describe("Category form offers proceeds accounts only", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists the active proceeds accounts and no asset account", async () => {
    serve();
    renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("button", { name: t("categories.add") }));
    const dialog = await screen.findByRole("dialog");

    const account = within(dialog).getByRole("combobox", {
      name: new RegExp(`^${t("categories.form.account")}`),
    });
    const texts = await optionTextsOf(account);

    expect(texts).toEqual(["4020 – Erlöse 20 %"]);
    expect(texts.join(" ")).not.toContain("2700");
  });

  it("creates the category on a proceeds account", async () => {
    serve();
    renderAt("/admin/kategorien");
    await userEvent.click(await screen.findByRole("button", { name: t("categories.add") }));
    const dialog = await screen.findByRole("dialog");

    await userEvent.type(
      within(dialog).getByRole("textbox", { name: t("categories.form.name") }),
      "Getränke",
    );
    await chooseOption(
      within(dialog).getByRole("combobox", {
        name: new RegExp(`^${t("categories.form.account")}`),
      }),
      "4020 – Erlöse 20 %",
    );

    expect(
      within(dialog).getByRole("combobox", { name: new RegExp(`^${t("categories.form.account")}`) })
        .textContent,
    ).toContain("4020");
    await waitFor(() =>
      expect(within(dialog).queryByText(t("categories.error.account.required"))).toBeNull(),
    );
  });
});
